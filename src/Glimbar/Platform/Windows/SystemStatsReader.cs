using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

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

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private double _lastPollAt = -10.0;

	private ulong _previousIdleTime;

	private ulong _previousKernelTime;

	private ulong _previousUserTime;

	private IReadOnlyList<InterfaceCounters> _interfaces = Array.Empty<InterfaceCounters>();

	private double _lastNetworkSampleAt;

	private double _lastInterfaceRefreshAt = double.NegativeInfinity;

	private const double InterfaceRefreshSeconds = 2.0;

	private nint _usageQuery;

	private nint _cpuUtilityCounter;

	private nint _gpuEngineCounter;

	private nint _thermalQuery;

	private nint _temperatureCounter;

	private const double TemperatureIntervalSeconds = 0.8;

	private double _lastTemperatureReadAt = double.NegativeInfinity;

	private readonly GpuInstanceCache _gpuInstances = new GpuInstanceCache();

	private readonly List<(GpuEngineInstance? Instance, double Percent)> _gpuSamples = new List<(GpuEngineInstance?, double)>();

	private readonly GpuTemperatureReader _gpuTemperature = new GpuTemperatureReader();

	private bool _temperaturesLogged;

	private int _samplesSinceStartup;

	private bool _countersInitialized;

	private bool _sampleReady;

	private long? _primaryAdapterLuid;

	private bool _hasFocusedGpu;

	private long[] _loggedAdapters = [];

	private volatile int[] _focusProcessIds = Array.Empty<int>();

	private const int Idle = 0, Sampling = 1, Disposed = 2;
	private int _sampling;

	// A multi-word struct can otherwise be torn when a frame reads it mid-sample.
	private volatile object _current = StatsSnapshot.Empty;
	public StatsSnapshot Current => (StatsSnapshot)_current;

	private static readonly bool PreferSystemTimes = PercentMath.IsSupportedWindowsBuild(Environment.OSVersion.Version.Build);

	private static readonly Lazy<bool> CanReadThermalZones = new(() =>
	{
		if (!GetSystemPowerStatus(out var status) || WeatherValueConverter.IsValidSensorValue(status.BatteryFlags))
			return true;
		AppLogger.Log("Temperatures: a desktop (no battery); its thermal zones are not the CPU, so no CPU temperature");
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
			if (id > 0 && !current.Contains(id))
				return false;
		}
		foreach (int id in current)
		{
			if (!requested.Contains(id))
				return false;
		}
		return true;
	}

	public void RequestSampleIfDue(double intervalSeconds)
	{
		double totalSeconds = _clock.Elapsed.TotalSeconds;
		if (totalSeconds - _lastPollAt < intervalSeconds || Interlocked.CompareExchange(ref _sampling, Sampling, Idle) != Idle)
		{
			return;
		}
		_lastPollAt = totalSeconds;
		Task.Run(() =>
		{
			try
			{
				UpdateSnapshot();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Stats: " + exception.Message);
			}
			finally
			{
				// Either the last sampler or the disposer owns cleanup, never both.
				if (Interlocked.CompareExchange(ref _sampling, Idle, Sampling) == Disposed) ReleaseCounters();
			}
		});
	}

	private void UpdateSnapshot()
	{
		CollectCounters();
		float cpu = ReadCpuPercent();
		var memory = ReadMemory();
		var network = ReadNetworkRates();
		float? gpu = ReadGpuPercent();
		float? cpuTemperature = Current.CpuTemp;
		float? gpuTemperature = Current.GpuTemp;
		double now = _clock.Elapsed.TotalSeconds;
		if (now - _lastTemperatureReadAt >= TemperatureIntervalSeconds)
		{
			_lastTemperatureReadAt = now;
			cpuTemperature = ReadCpuTemperature();
			gpuTemperature = ReadGpuTemperature();
		}
		_current = new StatsSnapshot(cpu, gpu, memory.Percent, network.Down, network.Up,
			memory.UsedGb, memory.TotalGb, cpuTemperature, gpuTemperature);
		if (!_temperaturesLogged && _countersInitialized && ++_samplesSinceStartup >= 3)
		{
			_temperaturesLogged = true;
			AppLogger.Log($"Temperatures: CPU {FormatTemperature(cpuTemperature)}, GPU {FormatTemperature(gpuTemperature)}");
		}
	}

	private static string FormatTemperature(float? value) => value is { } degrees ? $"{degrees:0} °C" : "not reported";

	private float ReadCpuPercent()
	{
		float? systemTimes = ReadSystemCpuPercent();
		double? utility = null;
		if (!PreferSystemTimes && _sampleReady && _cpuUtilityCounter != 0)
		{
			var counters = Win32NativeApi.ReadGpuCounterArray(_cpuUtilityCounter);
			if (counters is { Count: > 0 })
				utility = PercentMath.ClampPercent(counters[0].Item2);
		}
		return (float?)PercentMath.SelectValue(PreferSystemTimes, utility, systemTimes) ?? Current.Cpu;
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

	private static (float Percent, double UsedGb, double TotalGb) ReadMemory()
	{
		const double bytesPerGiB = 1024.0 * 1024 * 1024;
		var memory = new MemoryStatusEx { Size = (uint)Marshal.SizeOf<MemoryStatusEx>() };
		if (!Win32NativeApi.GlobalMemoryStatusEx(ref memory))
			return default;
		ulong total = memory.TotalPhysicalBytes;
		ulong available = memory.AvailablePhysicalBytes;
		ulong used = total > available ? total - available : 0;
		return ((float)PercentMath.RemainingPercent(total, available), used / bytesPerGiB, total / bytesPerGiB);
	}

	private (double Down, double Up) ReadNetworkRates()
	{
		double now = _clock.Elapsed.TotalSeconds;
		IReadOnlyList<InterfaceCounters>? sample = null;
		if (now - _lastInterfaceRefreshAt < InterfaceRefreshSeconds && _interfaces.Count > 0)
			sample = NetworkInterfaceReader.RefreshCounters(_interfaces);
		if (sample is null)
		{
			sample = InterfaceRateSampler.SelectActiveInterfaces(NetworkInterfaceReader.ReadAllCounters());
			_lastInterfaceRefreshAt = now;
		}
		var rates = InterfaceRateSampler.CalculateBytesPerSecond(_interfaces, sample, now - _lastNetworkSampleAt);
		_interfaces = sample;
		_lastNetworkSampleAt = now;
		return rates;
	}

	private void CollectCounters()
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
			{
				_cpuUtilityCounter = 0;
			}
			if (Win32NativeApi.PdhAddEnglishCounter(_usageQuery, "\\GPU Engine(*)\\Utilization Percentage", 0, out _gpuEngineCounter) != 0)
			{
				_gpuEngineCounter = 0;
			}
			if (CanReadThermalZones.Value && Win32NativeApi.PdhOpenQuery(0, 0, out _thermalQuery) == 0 && Win32NativeApi.PdhAddEnglishCounter(_thermalQuery, "\\Thermal Zone Information(*)\\High Precision Temperature", 0, out _temperatureCounter) != 0)
			{
				Win32NativeApi.PdhCloseQuery(_thermalQuery);
				_thermalQuery = 0;
				_temperatureCounter = 0;
			}
			if (_cpuUtilityCounter == 0 && _gpuEngineCounter == 0)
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

	private float? ReadGpuPercent()
	{
		if (_usageQuery == 0 || _gpuEngineCounter == 0)
		{
			return null;
		}
		if (!_sampleReady)
		{
			return Current.Gpu;
		}
		Win32NativeApi.CollectGpuEngineUsage(_gpuEngineCounter, _gpuInstances, _gpuSamples);
		var loads = GpuInstanceParser.AggregateResolvedSamples(_gpuSamples, _focusProcessIds);
		LogAdapters(loads);
		if (GpuInstanceParser.SelectPrimaryLoad(loads, _primaryAdapterLuid) is not { } primary)
			return Current.Gpu;
		_primaryAdapterLuid = primary.Luid;
		_hasFocusedGpu = primary.FocusPercent > 0;
		return (float)primary.Percent;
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
		AppLogger.Log("GPU load: adapters " + string.Join(", ", _loggedAdapters.Select(luid => $"0x{luid:X}")));
	}

	private float? ReadCpuTemperature()
	{
		if (_thermalQuery == 0 || _temperatureCounter == 0 || Win32NativeApi.PdhCollectQueryData(_thermalQuery) != 0)
			return null;
		var readings = Win32NativeApi.ReadGpuCounterArray(_temperatureCounter);
		return (float?)WeatherValueConverter.FindOutdoorTemperature(readings.Select(counter => counter.Value));
	}

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	private static extern bool GetSystemPowerStatus(out BatteryPowerStatus status);

	private float? ReadGpuTemperature()
	{
		try
		{
			ulong reading = _gpuTemperature.ReadTemperatureTenthsCelsius(_primaryAdapterLuid);
			if (reading == 0 && !_hasFocusedGpu)
				reading = _gpuTemperature.ReadTemperatureTenthsCelsius();
			return (float?)WeatherValueConverter.CelsiusFromTenthsKelvin(reading);
		}
		catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
		{
			return null;
		}
	}

	public static string FormatBytesPerSecond(double bytesPerSecond)
	{
		if (!(bytesPerSecond >= 1048576.0))
		{
			if (bytesPerSecond >= 1024.0)
			{
				return $"{bytesPerSecond / 1024.0:0} KB/s";
			}
			return $"{bytesPerSecond:0} B/s";
		}
		return $"{bytesPerSecond / 1048576.0:0.0} MB/s";
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _sampling, Disposed) == Idle) ReleaseCounters();
	}

	private void ReleaseCounters()
	{
		if (_usageQuery != 0)
		{
			Win32NativeApi.PdhCloseQuery(_usageQuery);
		}
		_usageQuery = 0;
		if (_thermalQuery != 0)
		{
			Win32NativeApi.PdhCloseQuery(_thermalQuery);
		}
		_thermalQuery = 0;
		_gpuTemperature.Dispose();
	}
}
