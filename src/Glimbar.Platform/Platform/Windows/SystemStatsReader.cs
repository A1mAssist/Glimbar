using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Protocol;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

internal sealed class SystemStatsReader : IDisposable
{
	private struct BatteryPowerStatus
	{
		public byte AcLineStatus;
		public byte BatteryFlags;
		public byte BatteryPercent;
		public byte SystemStatus;
		public int BatteryLifeTime;
		public int BatteryFullLifeTime;
	}

	public const double BackgroundPollIntervalSeconds = 0.9;
	public const double VisiblePollIntervalSeconds = 0.1;

	private const double InterfaceRefreshSeconds = 2.0;
	private const double TemperatureIntervalSeconds = 0.8;
	private const double ProcessIntervalSeconds = 0.75;
	private const double BytesPerGiB = 1024.0 * 1024 * 1024;
	private const int Idle = 0, Sampling = 1, Disposed = 2;

	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly GpuInstanceCache _gpuInstances = new();
	private readonly List<(GpuEngineInstance? Instance, double Percent)> _gpuSamples = new();
	private readonly PdhCounterBuffer _pdhScratch = new();
	private readonly GpuTemperatureReader _gpuTemperature = new();
	private readonly NtSystemProcessReader _processReader = new();
	private readonly AutoResetEvent _sampleSignal = new(false);
	private readonly object _threadGate = new();
	private Thread? _sampleThread;
	private volatile bool _disposed;

	private double _lastPollAt = -10.0;
	private ulong _previousIdleTime;
	private ulong _previousKernelTime;
	private ulong _previousUserTime;
	private InterfaceCounters[] _interfaces = [];
	private InterfaceCounters[] _interfaceScratch = [];
	private double _lastNetworkSampleAt;
	private double _lastInterfaceRefreshAt = double.NegativeInfinity;
	private double _lastTemperatureReadAt = double.NegativeInfinity;
	private double _lastProcessReadAt = double.NegativeInfinity;
	private nint _usageQuery;
	private nint _cpuUtilityCounter;
	private nint _gpuEngineCounter;
	private nint _gpuMemoryCounter;
	private nint _diskReadCounter;
	private nint _diskWriteCounter;
	private nint _thermalQuery;
	private nint _temperatureCounter;
	private bool _temperaturesLogged;
	private bool _processFailureLogged;
	private int _samplesSinceStartup;
	private bool _countersInitialized;
	private bool _sampleReady;
	private bool _sampleGpu = true;
	private long? _primaryAdapterLuid;
	private long[] _loggedAdapters = [];
	private volatile int[] _focusProcessIds = Array.Empty<int>();
	private int _sampling;

	// A multi-word struct can otherwise be torn when a frame reads it mid-sample.
	private volatile object _current = StatsSnapshot.Empty;
	public StatsSnapshot Current => (StatsSnapshot)_current;

	private static readonly bool PreferSystemTimes = PercentMath.IsSupportedWindowsBuild(Environment.OSVersion.Version.Build);

	private static readonly Lazy<bool> CanReadThermalZones = new(() =>
	{
		if (!GetSystemPowerStatus(out var status) || WeatherValueConverter.IsValidSensorValue(status.BatteryFlags))
			return true;
		PlatformLog.Log("Temperatures: a desktop (no battery); its thermal zones are not the CPU, so no CPU temperature");
		return false;
	});

	public void SetFocusProcessIds(int topWindowProcessId, int fullscreenProcessId, int foregroundGameProcessId)
	{
		ReadOnlySpan<int> requested = [topWindowProcessId, fullscreenProcessId, foregroundGameProcessId];
		if (!HasSameFocusProcesses(_focusProcessIds, requested))
			_focusProcessIds = requested.ToArray().Where(id => id > 0).Distinct().ToArray();
	}

	private static bool HasSameFocusProcesses(ReadOnlySpan<int> current, ReadOnlySpan<int> requested)
	{
		foreach (int id in requested)
		{
			if (id > 0 && !Contains(current, id))
				return false;
		}
		foreach (int id in current)
		{
			if (!Contains(requested, id))
				return false;
		}
		return true;
	}

	private static bool Contains(ReadOnlySpan<int> values, int value)
	{
		foreach (int candidate in values)
		{
			if (candidate == value)
				return true;
		}
		return false;
	}

	public void RequestSampleIfDue(double intervalSeconds, bool includeGpu = true)
	{
		double totalSeconds = _clock.Elapsed.TotalSeconds;
		if (_disposed || totalSeconds - _lastPollAt < intervalSeconds)
			return;
		if (SystemActionService.IsSessionLocked())
		{
			_lastPollAt = totalSeconds;
			return;
		}
		if (Interlocked.CompareExchange(ref _sampling, Sampling, Idle) != Idle)
			return;
		_lastPollAt = totalSeconds;
		_sampleGpu = includeGpu;
		EnsureSampleThread();
		_sampleSignal.Set();
	}

	private void EnsureSampleThread()
	{
		if (_sampleThread != null)
			return;
		lock (_threadGate)
		{
			if (_sampleThread != null)
				return;
			var thread = new Thread(SampleLoop)
			{
				IsBackground = true,
				Name = "Glimbar system stats",
				Priority = ThreadPriority.BelowNormal
			};
			_sampleThread = thread;
			thread.Start();
		}
	}

	private void SampleLoop()
	{
		while (!_disposed)
		{
			_sampleSignal.WaitOne();
			if (_disposed)
				break;
			if (Volatile.Read(ref _sampling) == Sampling)
				SampleOnce();
		}
		if (Interlocked.Exchange(ref _sampling, Idle) == Disposed)
			ReleaseCounters();
	}

	private void SampleOnce()
	{
		try
		{
			UpdateSnapshot();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Stats: " + exception.Message);
		}
		finally
		{
			// Either the last sampler or the disposer owns cleanup, never both.
			if (Interlocked.CompareExchange(ref _sampling, Idle, Sampling) == Disposed) ReleaseCounters();
		}
	}

	private void UpdateSnapshot()
	{
		double now = _clock.Elapsed.TotalSeconds;
		StatsSnapshot previous = Current;
		StatsUnavailable unavailable = previous.Unavailable;
		CollectCounters(_sampleGpu);

		bool cpuAvailable = TryReadCpuPercent(out float cpu);
		SetUnavailable(ref unavailable, StatsUnavailable.Cpu, !cpuAvailable);

		float memoryPercent = 0f;
		double usedGb = 0.0, totalGb = 0.0;
		bool memoryAvailable = false;
		if (ReadMemory() is { } memory)
		{
			memoryPercent = memory.Percent;
			usedGb = memory.UsedGb;
			totalGb = memory.TotalGb;
			memoryAvailable = true;
		}
		SetUnavailable(ref unavailable, StatsUnavailable.Memory, !memoryAvailable);

		double down = 0.0, up = 0.0;
		bool networkAvailable = false;
		if (ReadNetworkRates() is { } network)
		{
			down = network.Down;
			up = network.Up;
			networkAvailable = true;
		}
		SetUnavailable(ref unavailable, StatsUnavailable.Network, !networkAvailable);

		float? gpu = previous.Gpu;
		double? gpuMemoryUsed = previous.GpuMemoryUsedGb;
		double? gpuMemoryTotal = previous.GpuMemoryTotalGb;
		if (_sampleGpu)
		{
			gpu = ReadGpuPercent(out bool gpuAvailable);
			SetUnavailable(ref unavailable, StatsUnavailable.Gpu, !gpuAvailable);
			if (!gpuAvailable)
				gpu = null;
			ReadGpuMemory(out gpuMemoryUsed, out gpuMemoryTotal, out bool memoryAvailableForGpu);
			SetUnavailable(ref unavailable, StatsUnavailable.GpuMemory, !memoryAvailableForGpu);
			if (!memoryAvailableForGpu)
			{
				gpuMemoryUsed = null;
				gpuMemoryTotal = null;
			}
		}

		double? diskRead = previous.DiskReadBytesPerSec;
		double? diskWrite = previous.DiskWriteBytesPerSec;
		ReadDiskRates(out diskRead, out diskWrite, out bool diskAvailable);
		SetUnavailable(ref unavailable, StatsUnavailable.Disk, !diskAvailable);
		if (!diskAvailable)
		{
			diskRead = null;
			diskWrite = null;
		}

		float? cpuTemperature = previous.CpuTemp;
		float? gpuTemperature = previous.GpuTemp;
		float? gpuPower = previous.GpuPowerPercent;
		int? gpuFan = previous.GpuFanRpm;
		if (now - _lastTemperatureReadAt >= TemperatureIntervalSeconds)
		{
			_lastTemperatureReadAt = now;
			cpuTemperature = ReadCpuTemperature();
			if (_temperatureCounter != 0)
				SetUnavailable(ref unavailable, StatsUnavailable.CpuTemperature, !cpuTemperature.HasValue);
			if (_sampleGpu)
			{
				GpuTemperatureReader.GpuAdapterPerformance performance = _gpuTemperature.ReadPerformance(_primaryAdapterLuid);
				gpuTemperature = performance.TemperatureCelsius;
				gpuPower = performance.PowerPercent;
				gpuFan = performance.FanRpm;
				SetUnavailable(ref unavailable, StatsUnavailable.GpuTemperature, !gpuTemperature.HasValue);
				SetUnavailable(ref unavailable, StatsUnavailable.GpuPerformance, !gpuPower.HasValue && !gpuFan.HasValue);
			}
		}

		ProcessUsageReading? topProcess = previous.TopProcess;
		bool processUnavailable = (unavailable & StatsUnavailable.Processes) != 0;
		if (now - _lastProcessReadAt >= ProcessIntervalSeconds)
		{
			_lastProcessReadAt = now;
			try
			{
				IReadOnlyList<ProcessUsageReading> top = _processReader.ReadTop(1);
				topProcess = top.Count > 0 ? top[0] : null;
				processUnavailable = topProcess is null;
				if (topProcess is not null)
					_processFailureLogged = false;
			}
			catch (Exception exception)
			{
				topProcess = null;
				processUnavailable = true;
				if (!_processFailureLogged)
				{
					_processFailureLogged = true;
					PlatformLog.Log("Stats processes: " + exception.Message);
				}
			}
		}
		SetUnavailable(ref unavailable, StatsUnavailable.Processes, processUnavailable);

		_current = new StatsSnapshot(
			cpu, gpu, memoryPercent, down, up, usedGb, totalGb,
			cpuTemperature, gpuTemperature,
			gpuMemoryUsed, gpuMemoryTotal,
			diskRead, diskWrite,
			gpuPower, gpuFan,
			topProcess, unavailable,
			DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
		if (!_temperaturesLogged && _countersInitialized && ++_samplesSinceStartup >= 3)
		{
			_temperaturesLogged = true;
			PlatformLog.Log($"Temperatures: CPU thermal zone {FormatTemperature(cpuTemperature)}, GPU {FormatTemperature(gpuTemperature)}, power {gpuPower?.ToString("0.0") ?? "n/a"}%, fan {gpuFan?.ToString() ?? "n/a"} rpm");
		}
	}

	private static void SetUnavailable(ref StatsUnavailable flags, StatsUnavailable flag, bool unavailable)
	{
		if (unavailable)
			flags |= flag;
		else
			flags &= ~flag;
	}

	private static string FormatTemperature(float? value) => value is { } degrees ? $"{degrees:0} °C" : "not reported";

	private bool TryReadCpuPercent(out float percent)
	{
		percent = 0f;
		float? systemTimes = ReadSystemCpuPercent();
		double? utility = null;
		if (!PreferSystemTimes && _sampleReady && _cpuUtilityCounter != 0)
		{
			var counters = Win32NativeApi.ReadGpuCounterArray(_cpuUtilityCounter, _pdhScratch);
			if (counters is { Count: > 0 })
				utility = PercentMath.ClampPercent(counters[0].Item2);
		}
		double? selected = PercentMath.SelectValue(PreferSystemTimes, utility, systemTimes);
		if (selected is not double value)
			return false;
		percent = (float)value;
		return true;
	}

	private float? ReadSystemCpuPercent()
	{
		if (!Win32NativeApi.GetSystemTimes(out var idle, out var kernel, out var user))
			return null;
		bool firstSample = _previousKernelTime == 0;
		double? usage = PercentMath.UsedPercent(idle.ToTicks() - _previousIdleTime,
			kernel.ToTicks() - _previousKernelTime, user.ToTicks() - _previousUserTime);
		_previousIdleTime = idle.ToTicks();
		_previousKernelTime = kernel.ToTicks();
		_previousUserTime = user.ToTicks();
		return firstSample ? null : (float?)usage;
	}

	private static (float Percent, double UsedGb, double TotalGb)? ReadMemory()
	{
		var memory = new MemoryStatusEx { Size = (uint)Marshal.SizeOf<MemoryStatusEx>() };
		if (!Win32NativeApi.GlobalMemoryStatusEx(ref memory))
			return null;
		ulong total = memory.TotalPhysicalBytes;
		ulong available = memory.AvailablePhysicalBytes;
		ulong used = total > available ? total - available : 0;
		return ((float)PercentMath.RemainingPercent(total, available), used / BytesPerGiB, total / BytesPerGiB);
	}

	private (double Down, double Up)? ReadNetworkRates()
	{
		double now = _clock.Elapsed.TotalSeconds;
		InterfaceCounters[] previousInterfaces = _interfaces;
		if (now - _lastInterfaceRefreshAt < InterfaceRefreshSeconds && previousInterfaces.Length > 0 &&
			NetworkInterfaceReader.RefreshCounters(previousInterfaces, _interfaceScratch))
		{
			var rates = InterfaceRateSampler.CalculateBytesPerSecond(previousInterfaces, _interfaceScratch, now - _lastNetworkSampleAt);
			_interfaces = _interfaceScratch;
			_interfaceScratch = previousInterfaces;
			_lastNetworkSampleAt = now;
			return rates;
		}
		IReadOnlyList<InterfaceCounters> selected = InterfaceRateSampler.SelectActiveInterfaces(NetworkInterfaceReader.ReadAllCounters());
		if (selected.Count == 0)
			return null;
		InterfaceCounters[] currentInterfaces = new InterfaceCounters[selected.Count];
		for (int index = 0; index < currentInterfaces.Length; index++)
			currentInterfaces[index] = selected[index];
		_lastInterfaceRefreshAt = now;
		var refreshedRates = InterfaceRateSampler.CalculateBytesPerSecond(previousInterfaces, currentInterfaces, now - _lastNetworkSampleAt);
		_interfaces = currentInterfaces;
		_interfaceScratch = new InterfaceCounters[currentInterfaces.Length];
		_lastNetworkSampleAt = now;
		return refreshedRates;
	}

	private void CollectCounters(bool includeGpu)
	{
		_sampleReady = false;
		if (!_countersInitialized)
		{
			_countersInitialized = true;
			if (Win32NativeApi.PdhOpenQuery(0, 0, out _usageQuery) != 0)
			{
				_usageQuery = 0;
				return;
			}
			if (PreferSystemTimes || Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\Processor Information(_Total)\\% Processor Utility", 0, out _cpuUtilityCounter) != 0)
				_cpuUtilityCounter = 0;
			if (Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\GPU Engine(*)\\Utilization Percentage", 0, out _gpuEngineCounter) != 0)
				_gpuEngineCounter = 0;
			if (Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\GPU Adapter Memory(*)\\Dedicated Usage", 0, out _gpuMemoryCounter) != 0)
				_gpuMemoryCounter = 0;
			if (Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\PhysicalDisk(_Total)\\Disk Read Bytes/sec", 0, out _diskReadCounter) != 0)
				_diskReadCounter = 0;
			if (Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\PhysicalDisk(_Total)\\Disk Write Bytes/sec", 0, out _diskWriteCounter) != 0)
				_diskWriteCounter = 0;
			if (CanReadThermalZones.Value && Win32NativeApi.PdhOpenQuery(0, 0, out _thermalQuery) == 0 &&
				Win32NativeApi.PdhAddEnglishCounter(_thermalQuery, "\\Thermal Zone Information(*)\\High Precision Temperature", 0, out _temperatureCounter) != 0)
			{
				Win32NativeApi.PdhCloseQuery(_thermalQuery);
				_thermalQuery = 0;
				_temperatureCounter = 0;
			}
			if (_cpuUtilityCounter == 0 && _gpuEngineCounter == 0 && _gpuMemoryCounter == 0 && _diskReadCounter == 0 && _diskWriteCounter == 0)
			{
				Win32NativeApi.PdhCloseQuery(_usageQuery);
				_usageQuery = 0;
			}
			else
			{
				Win32NativeApi.PdhCollectQueryData(_usageQuery);
			}
		}
		else if (_usageQuery != 0)
		{
			_sampleReady = Win32NativeApi.PdhCollectQueryData(_usageQuery) == 0;
		}
	}

	private float? ReadGpuPercent(out bool available)
	{
		available = false;
		if (_usageQuery == 0 || _gpuEngineCounter == 0 || !_sampleReady)
			return null;
		Win32NativeApi.CollectGpuEngineUsage(_gpuEngineCounter, _gpuInstances, _gpuSamples, _pdhScratch);
		var loads = GpuInstanceParser.AggregateResolvedSamples(_gpuSamples, _focusProcessIds);
		LogAdapters(loads);
		if (GpuInstanceParser.SelectPrimaryLoad(loads, _primaryAdapterLuid) is not { } primary)
			return null;
		_primaryAdapterLuid = primary.Luid;
		available = true;
		return (float)primary.Percent;
	}

	private void ReadGpuMemory(out double? usedGb, out double? totalGb, out bool available)
	{
		usedGb = null;
		totalGb = null;
		available = false;
		if (_gpuMemoryCounter == 0 || !_sampleReady)
			return;
		var readings = Win32NativeApi.ReadGpuCounterArray(_gpuMemoryCounter, _pdhScratch);
		IReadOnlyList<GpuMemoryInstance> instances = GpuMemoryUsageParser.Aggregate(
			readings.Select(reading => (reading.Name, reading.Value)));
		if (GpuMemoryUsageParser.SelectPrimary(instances, _primaryAdapterLuid) is not { } selected)
			return;
		_primaryAdapterLuid ??= selected.Luid;
		usedGb = Math.Max(0.0, selected.Bytes) / BytesPerGiB;
		long? capacity = _gpuTemperature.ReadDedicatedMemoryBytes(_primaryAdapterLuid);
		if (capacity is long capacityBytes && capacityBytes > 0)
			totalGb = capacityBytes / BytesPerGiB;
		available = true;
	}

	private void ReadDiskRates(out double? read, out double? write, out bool available)
	{
		read = null;
		write = null;
		available = false;
		if (!_sampleReady
			|| !Win32NativeApi.TryReadPdhCounter(_diskReadCounter, out double readValue)
			|| !Win32NativeApi.TryReadPdhCounter(_diskWriteCounter, out double writeValue))
			return;
		available = true;
		read = Math.Max(0.0, readValue);
		write = Math.Max(0.0, writeValue);
	}

	private void LogAdapters(IReadOnlyList<GpuAdapterLoad> adapters)
	{
		if (_loggedAdapters.Length == adapters.Count)
		{
			int i = 0;
			while (i < _loggedAdapters.Length && _loggedAdapters[i] == adapters[i].Luid) i++;
			if (i == _loggedAdapters.Length) return;
		}
		_loggedAdapters = adapters.Select(adapter => adapter.Luid).ToArray();
		PlatformLog.Log("GPU load: adapters " + string.Join(", ", _loggedAdapters.Select(luid => $"0x{luid:X}")));
	}

	private float? ReadCpuTemperature()
	{
		if (_thermalQuery == 0 || _temperatureCounter == 0 || Win32NativeApi.PdhCollectQueryData(_thermalQuery) != 0)
			return null;
		var readings = Win32NativeApi.ReadGpuCounterArray(_temperatureCounter, _pdhScratch);
		return (float?)WeatherValueConverter.FindOutdoorTemperature(readings.Select(counter => counter.Value));
	}

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	private static extern bool GetSystemPowerStatus(out BatteryPowerStatus status);

	public static string FormatBytesPerSecond(double bytesPerSecond)
	{
		if (!(bytesPerSecond >= 1048576.0))
		{
			if (bytesPerSecond >= 1024.0)
				return $"{bytesPerSecond / 1024.0:0} KB/s";
			return $"{bytesPerSecond:0} B/s";
		}
		return $"{bytesPerSecond / 1048576.0:0.0} MB/s";
	}

	public void Dispose()
	{
		_disposed = true;
		_sampleSignal.Set();
		if (Interlocked.Exchange(ref _sampling, Disposed) == Idle) ReleaseCounters();
		Thread? thread = _sampleThread;
		if (thread != null && thread != Thread.CurrentThread && thread.Join(2000))
			_sampleSignal.Dispose();
	}

	private void ReleaseCounters()
	{
		if (_usageQuery != 0)
			Win32NativeApi.PdhCloseQuery(_usageQuery);
		_usageQuery = 0;
		if (_thermalQuery != 0)
			Win32NativeApi.PdhCloseQuery(_thermalQuery);
		_thermalQuery = 0;
		_pdhScratch.Dispose();
		_gpuTemperature.Dispose();
		_processReader.Dispose();
	}
}
