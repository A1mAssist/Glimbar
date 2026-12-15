using System;
using System.Collections.Generic;
using Glimbar.Core.Diagnostics;

namespace Glimbar.Core.UiSupport;

public sealed class FpsMonitor
{
	public const double MinimumFrameIntervalSeconds = 0.1;

	private const double _smoothingFactor = 0.5;

	private const double _outlierRatio = 0.25;

	private readonly long _ticksPerSecond;

	private readonly SwapchainFrameClock _frameClock;

	private volatile HashSet<int> _trackedProcessIds = new HashSet<int>();

	private long _lastFrameTicks;

	private long _baselineTicks;

	private bool _hasFrameBaseline;

	public FpsState State { get; private set; }

	public double? SmoothedFps { get; private set; }

	public int MeasuredProcessId { get; private set; }

	private FrameTimeGraph? _lastFrameTimeGraph;

	public bool FrameTimeGraphEnabled { get; set; }

	private const ulong _invalidSwapchainId = ulong.MaxValue;

	private readonly HashSet<int> _engineProcessIds = new HashSet<int>();

	public FrameRate? LastFrameRate { get; private set; }

	public FrameTimeGraph? LastFrameTimeGraph
	{
		get
		{
			return _lastFrameTimeGraph;
		}
		private set
		{
			_lastFrameTimeGraph = value;
		}
	}

	public FpsMonitor(long ticksPerSecond)
	{
		_ticksPerSecond = ticksPerSecond;
		_frameClock = new SwapchainFrameClock(ticksPerSecond);
	}

	public IReadOnlyCollection<int> TrackedProcessIds => _trackedProcessIds;

	public bool ShouldAttemptTraceStart()
	{
		return State is not (FpsState.Running or FpsState.Unavailable);
	}

	public void SetProcessIds(IEnumerable<int> processIds)
	{
		HashSet<int> nextProcessIds = new HashSet<int>();
		foreach (int processId in processIds)
		{
			if (processId > 0)
			{
				nextProcessIds.Add(processId);
			}
		}
		HashSet<int> previousProcessIds = _trackedProcessIds;
		if (!nextProcessIds.SetEquals(previousProcessIds))
		{
			_trackedProcessIds = nextProcessIds;
			if (!nextProcessIds.Overlaps(previousProcessIds))
			{
				SmoothedFps = (double?)null;
				MeasuredProcessId = 0;
				LastFrameTimeGraph = null;
				_hasFrameBaseline = false;
			}
		}
	}

	public bool RecordGpuSample(int processId, Guid adapterLuid, ushort counterId, ulong swapchain, long timestamp)
	{
		bool isEngineCounter = GpuCounterCatalog.IsEngineCounter(adapterLuid, counterId);
		if (!isEngineCounter && !GpuCounterCatalog.IsMemoryCounter(adapterLuid, counterId))
		{
			return false;
		}
		if (State != FpsState.Running || timestamp < _baselineTicks)
		{
			return false;
		}
		if (isEngineCounter)
		{
			if (_engineProcessIds.Add(processId))
			{
				_frameClock.Remove(processId, ulong.MaxValue);
			}
			_frameClock.RecordFrame(processId, swapchain, timestamp);
		}
		else if (!_engineProcessIds.Contains(processId))
		{
			_frameClock.RecordFrame(processId, ulong.MaxValue, timestamp);
		}
		return true;
	}

	public long[] GetFrameTimes(FrameRate frameRate, double seconds)
	{
		return _frameClock.GetTimestamps(frameRate.Pid, frameRate.Swapchain, seconds);
	}

	public void RecordFrame(long timestamp)
	{
		LastFrameRate = (FrameRate?)null;
		if (State != FpsState.Running || (_hasFrameBaseline && (double)(timestamp - _lastFrameTicks) < 0.1 * (double)_ticksPerSecond))
		{
			return;
		}
		_lastFrameTicks = timestamp;
		_hasFrameBaseline = true;
		LastFrameRate = _frameClock.MeasureFrameRate(_trackedProcessIds, timestamp);
		if (LastFrameRate is not { } sample)
		{
			SmoothedFps = null;
			MeasuredProcessId = 0;
			LastFrameTimeGraph = null;
			return;
		}
		SmoothedFps = SmoothedFps is double previous && sample.Pid == MeasuredProcessId
			? SmoothFps(previous, sample.Fps) : sample.Fps;
		MeasuredProcessId = sample.Pid;
		LastFrameTimeGraph = FrameTimeGraphEnabled ? FrameTimeGraph.Build(GetFrameTimes(sample, 2.0), _ticksPerSecond) : null;
	}

	public static double SmoothFps(double previous, double current)
	{
		if (Math.Abs(current - previous) > Math.Max(1.0, previous * 0.25))
		{
			return current;
		}
		return previous + (current - previous) * 0.5;
	}

	public void Start(long startTimestamp)
	{
		_frameClock.Clear();
		_engineProcessIds.Clear();
		_baselineTicks = startTimestamp;
		_hasFrameBaseline = false;
		SmoothedFps = (double?)null;
		MeasuredProcessId = 0;
		LastFrameTimeGraph = null;
		State = FpsState.Running;
	}

	public void RequirePermission()
	{
		State = FpsState.NeedsPermission;
	}

	public void SetPermissionState(bool needsPermission)
	{
		State = needsPermission ? FpsState.NeedsPermission : FpsState.Unavailable;
	}

	public void Stop()
	{
		if (State != FpsState.Unavailable)
		{
			State = FpsState.Off;
		}
		_frameClock.Clear();
		SmoothedFps = (double?)null;
		MeasuredProcessId = 0;
		LastFrameTimeGraph = null;
	}
}
