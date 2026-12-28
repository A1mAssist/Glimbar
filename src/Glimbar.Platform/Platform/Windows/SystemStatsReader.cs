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
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

[Flags]
internal enum StatsDemand
{
	None = 0,
	Cpu = 1,
	CpuTemperature = 2,
	Gpu = 4,
	Memory = 8,
	Network = 16,
	Details = 32,
	MemoryFallback = 64,
	Overview = Cpu | CpuTemperature | Gpu | Memory,
	ComputerFace = Cpu | CpuTemperature | MemoryFallback
}

internal sealed class SystemStatsReader : IDisposable
{
	internal CpuTemperatureMonitor CpuTemperature { get; } = new();
	internal Func<bool> IsSessionLocked { get; init; } = SystemActionService.IsSessionLocked;

	public const double BackgroundPollIntervalSeconds = 0.9;
	public const double VisiblePollIntervalSeconds = 0.1;

	private const double InterfaceRefreshSeconds = 2.0;
	private const double TemperatureIntervalSeconds = 0.8;
	private const double ProcessIntervalSeconds = 0.75;
	private const double BytesPerGiB = 1024.0 * 1024 * 1024;

	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly GpuInstanceCache _gpuInstances = new();
	private readonly List<(GpuEngineInstance? Instance, double Percent)> _gpuSamples = new();
	private readonly PdhCounterBuffer _pdhScratch = new();
	private readonly GpuTemperatureReader _gpuTemperature = new();
	private GpuTemperatureReader.GpuAdapterPerformance _gpuPerformance;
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
	private readonly CounterQuery _cpuUtility = new(@"\Processor Information(_Total)\% Processor Utility");
	private readonly CounterQuery _gpuEngine = new(@"\GPU Engine(*)\Utilization Percentage");
	private readonly CounterQuery _gpuMemory = new(@"\GPU Adapter Memory(*)\Dedicated Usage");
	private readonly CounterQuery _disk = new(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
	private bool _temperaturesLogged;
	private bool _processFailureLogged;
	private int _samplesSinceStartup;
	private volatile StatsDemand _demand;
	private long? _primaryAdapterLuid;
	private long[] _loggedAdapters = [];
	private volatile int[] _focusProcessIds = Array.Empty<int>();
	private volatile bool _sampling;

	// A multi-word struct can otherwise be torn when a frame reads it mid-sample.
	private volatile object _current = StatsSnapshot.Empty;
	public StatsSnapshot Current => (StatsSnapshot)_current;

	private static readonly bool PreferSystemTimes = PercentMath.IsSupportedWindowsBuild(Environment.OSVersion.Version.Build);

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

	public void RequestSampleIfDue(double intervalSeconds, StatsDemand demand)
	{
		double now = _clock.Elapsed.TotalSeconds;
		if (_disposed || (demand == _demand && (demand == StatsDemand.None || _sampling || now - _lastPollAt < intervalSeconds)))
			return;
		if (demand != StatsDemand.None && IsSessionLocked())
			demand = StatsDemand.None;
		if (demand == StatsDemand.None && _demand == StatsDemand.None) return;
		lock (_threadGate)
		{
			if (_disposed) return;
			_lastPollAt = now;
			_demand = demand;
			if (_sampleThread == null)
			{
				_sampleThread = new Thread(SampleLoop)
				{
					IsBackground = true,
					Name = "Glimbar system stats",
					Priority = ThreadPriority.BelowNormal
				};
				_sampleThread.Start();
			}
			_sampleSignal.Set();
		}
	}

	private void SampleLoop()
	{
		while (true)
		{
			_sampleSignal.WaitOne();
			if (_disposed) break;
			_sampling = true;
			try
			{
				UpdateSnapshot(_demand);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Stats: " + exception.Message);
			}
			finally
			{
				_sampling = false;
			}
		}
		ReleaseCounters();
	}

	private void UpdateSnapshot(StatsDemand demand)
	{
		bool cpuRequested = demand.HasFlag(StatsDemand.Cpu);
		bool gpuRequested = demand.HasFlag(StatsDemand.Gpu);
		bool details = demand.HasFlag(StatsDemand.Details);
		bool networkRequested = details || demand.HasFlag(StatsDemand.Network);
		_cpuUtility.Collect(cpuRequested && !PreferSystemTimes);
		_gpuEngine.Collect(gpuRequested);
		_gpuMemory.Collect(details);
		_disk.Collect(details);

		// Never average a rate over time the corresponding surface was hidden.
		if (!cpuRequested) _previousKernelTime = 0;
		if (!networkRequested) _interfaces = _interfaceScratch = [];
		if (!gpuRequested && !details) _lastTemperatureReadAt = double.NegativeInfinity;
		if (!details && !double.IsNegativeInfinity(_lastProcessReadAt))
		{
			_lastProcessReadAt = double.NegativeInfinity;
			_processReader.ResetBaseline();
		}
		if (demand == StatsDemand.None)
		{
			_current = StatsSnapshot.Empty;
			return;
		}

		double now = _clock.Elapsed.TotalSeconds;
		StatsUnavailable unavailable = StatsUnavailable.None;
		float cpu = 0;
		if (!cpuRequested || !TryReadCpuPercent(out cpu)) unavailable |= StatsUnavailable.Cpu;
		float? cpuTemperature = demand.HasFlag(StatsDemand.CpuTemperature) ? CpuTemperature.ReadIfDue() : null;
		if (cpuTemperature == null) unavailable |= StatsUnavailable.CpuTemperature;

		bool memoryRequested = details || demand.HasFlag(StatsDemand.Memory) ||
			(cpuTemperature == null && demand.HasFlag(StatsDemand.MemoryFallback));
		var memory = memoryRequested ? ReadMemory() : null;
		if (memory == null) unavailable |= StatsUnavailable.Memory;
		var network = networkRequested ? ReadNetworkRates() : null;
		if (network == null) unavailable |= StatsUnavailable.Network;

		float? gpu = gpuRequested ? ReadGpuPercent() : null;
		if (gpu == null) unavailable |= StatsUnavailable.Gpu;
		double? gpuMemoryUsed = null, gpuMemoryTotal = null, diskRead = null, diskWrite = null;
		ProcessUsageReading? topProcess = null;
		if (details)
		{
			ReadGpuMemory(out gpuMemoryUsed, out gpuMemoryTotal);
			ReadDiskRates(out diskRead, out diskWrite);
			topProcess = ReadTopProcess(now);
		}
		if (gpuMemoryUsed == null) unavailable |= StatsUnavailable.GpuMemory;
		if (diskRead == null) unavailable |= StatsUnavailable.Disk;
		if (topProcess == null) unavailable |= StatsUnavailable.Processes;

		// One adapter query supplies the overview temperature and both detail readouts.
		if ((gpuRequested || details) && now - _lastTemperatureReadAt >= TemperatureIntervalSeconds)
		{
			_lastTemperatureReadAt = now;
			_gpuPerformance = _gpuTemperature.ReadPerformance(_primaryAdapterLuid);
		}
		float? gpuTemperature = gpuRequested ? _gpuPerformance.TemperatureCelsius : null;
		float? gpuPower = details ? _gpuPerformance.PowerPercent : null;
		int? gpuFan = details ? _gpuPerformance.FanRpm : null;
		if (gpuTemperature == null) unavailable |= StatsUnavailable.GpuTemperature;
		if (gpuPower == null && gpuFan == null) unavailable |= StatsUnavailable.GpuPerformance;

		_current = new StatsSnapshot(
			cpu, gpu, memory?.Percent ?? 0, network?.Down ?? 0, network?.Up ?? 0, memory?.UsedGb ?? 0, memory?.TotalGb ?? 0,
			cpuTemperature, gpuTemperature, gpuMemoryUsed, gpuMemoryTotal, diskRead, diskWrite,
			gpuPower, gpuFan, topProcess, unavailable, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
		if (!_temperaturesLogged && (demand.HasFlag(StatsDemand.CpuTemperature) || gpuRequested) && ++_samplesSinceStartup >= 3)
		{
			_temperaturesLogged = true;
			PlatformLog.Log($"Temperatures: CPU ({CpuTemperature.Status}) {FormatTemperature(cpuTemperature)}, GPU {FormatTemperature(gpuTemperature)}, power {gpuPower?.ToString("0.0") ?? "n/a"}%, fan {gpuFan?.ToString() ?? "n/a"} rpm");
		}
	}

	private ProcessUsageReading? ReadTopProcess(double now)
	{
		if (now - _lastProcessReadAt < ProcessIntervalSeconds) return Current.TopProcess;
		_lastProcessReadAt = now;
		try
		{
			var top = _processReader.ReadTop(1);
			if (top.Count == 0) return null;
			_processFailureLogged = false;
			return top[0];
		}
		catch (Exception exception)
		{
			if (!_processFailureLogged) PlatformLog.Log("Stats processes: " + exception.Message);
			_processFailureLogged = true;
			return null;
		}
	}

	private static string FormatTemperature(float? value) => value is { } degrees ? $"{degrees:0} °C" : "not reported";

	private bool TryReadCpuPercent(out float percent)
	{
		percent = 0f;
		float? systemTimes = ReadSystemCpuPercent();
		double? utility = null;
		if (_cpuUtility.Ready)
		{
			var counters = Win32NativeApi.ReadGpuCounterArray(_cpuUtility.First, _pdhScratch);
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
		return previousInterfaces.Length == 0 ? null : refreshedRates;
	}

	// PDH samples every counter in a query, even when its value isn't read.
	private sealed class CounterQuery(string path, string? secondPath = null) : IDisposable
	{
		private nint _query;
		private bool _initialized;
		private bool _primed;
		internal bool Ready { get; private set; }
		internal nint First { get; private set; }
		internal nint Second { get; private set; }

		internal void Collect(bool enabled)
		{
			if (enabled && !_initialized)
			{
				_initialized = true;
				if (Win32NativeApi.PdhOpenQuery(0, 0, out var query) != 0) return;
				_query = query;
				if (Win32NativeApi.PdhAddEnglishCounter(query, path, 0, out var first) != 0)
				{
					Dispose();
					return;
				}
				First = first;
				if (secondPath != null)
				{
					if (Win32NativeApi.PdhAddEnglishCounter(_query, secondPath, 0, out var second) != 0)
					{
						Dispose();
						return;
					}
					Second = second;
				}
			}
			bool sampled = enabled && _query != 0 && Win32NativeApi.PdhCollectQueryData(_query) == 0;
			Ready = _primed && sampled;
			_primed = sampled;
		}

		public void Dispose()
		{
			if (_query != 0) Win32NativeApi.PdhCloseQuery(_query);
			_query = 0;
		}
	}

	private float? ReadGpuPercent()
	{
		if (!_gpuEngine.Ready) return null;
		Win32NativeApi.CollectGpuEngineUsage(_gpuEngine.First, _gpuInstances, _gpuSamples, _pdhScratch);
		var loads = GpuInstanceParser.AggregateResolvedSamples(_gpuSamples, _focusProcessIds);
		LogAdapters(loads);
		if (GpuInstanceParser.SelectPrimaryLoad(loads, _primaryAdapterLuid) is not { } primary)
			return null;
		_primaryAdapterLuid = primary.Luid;
		return (float)primary.Percent;
	}

	private void ReadGpuMemory(out double? usedGb, out double? totalGb)
	{
		usedGb = totalGb = null;
		if (!_gpuMemory.Ready) return;
		var readings = Win32NativeApi.ReadGpuCounterArray(_gpuMemory.First, _pdhScratch);
		IReadOnlyList<GpuMemoryInstance> instances = GpuMemoryUsageParser.Aggregate(
			readings.Select(reading => (reading.Name, reading.Value)));
		if (GpuMemoryUsageParser.SelectPrimary(instances, _primaryAdapterLuid) is not { } selected)
			return;
		_primaryAdapterLuid = selected.Luid;
		usedGb = Math.Max(0.0, selected.Bytes) / BytesPerGiB;
		long? capacity = _gpuTemperature.ReadDedicatedMemoryBytes(_primaryAdapterLuid);
		if (capacity is long capacityBytes && capacityBytes > 0)
			totalGb = capacityBytes / BytesPerGiB;
	}

	private void ReadDiskRates(out double? read, out double? write)
	{
		read = write = null;
		if (!_disk.Ready
			|| !Win32NativeApi.TryReadPdhCounter(_disk.First, out double readValue)
			|| !Win32NativeApi.TryReadPdhCounter(_disk.Second, out double writeValue))
			return;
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
		lock (_threadGate)
		{
			if (_disposed) return;
			_disposed = true;
			_sampleSignal.Set();
		}
		CpuTemperature.Dispose();
		Thread? thread = _sampleThread;
		if (thread == null) ReleaseCounters();
		if (thread == null || (thread != Thread.CurrentThread && thread.Join(2000)))
			_sampleSignal.Dispose();
	}

	private void ReleaseCounters()
	{
		_cpuUtility.Dispose();
		_gpuEngine.Dispose();
		_gpuMemory.Dispose();
		_disk.Dispose();
		_pdhScratch.Dispose();
		_gpuTemperature.Dispose();
		_processReader.Dispose();
	}
}
