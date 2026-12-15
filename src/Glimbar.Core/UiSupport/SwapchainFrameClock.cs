using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Glimbar.Core.UiSupport;

public sealed class SwapchainFrameClock
{
	[DefaultMember("Item")]
	private sealed class SwapchainFrameClockState
	{
		private readonly long[] _timestamps = new long[1024];

		private int _writeIndex;

		public int Count { get; private set; }

		public long LatestTimestamp { get; private set; } = long.MinValue;

		public long GetTimestampAt(int index)
		{
			return _timestamps[index];
		}

		public void Append(long timestamp)
		{
			_timestamps[_writeIndex] = timestamp;
			_writeIndex = (_writeIndex + 1) % 1024;
			if (Count < 1024)
			{
				Count++;
			}
			if (timestamp > LatestTimestamp)
			{
				LatestTimestamp = timestamp;
			}
		}
	}

	private const int _historyCapacity = 1024;

	public const double SampleWindowSeconds = 1.0;

	public const double MaximumLookbackSeconds = 2.0;

	private const double _minWindowSeconds = 0.5;

	private const double _staleSeconds = 5.0;

	private readonly long _ticksPerSecond;

	private readonly Dictionary<(int Pid, ulong Swapchain), SwapchainFrameClockState> _clocks = new Dictionary<(int, ulong), SwapchainFrameClockState>();

	private readonly object _sync = new object();

	public SwapchainFrameClock(long ticksPerSecond)
	{
		if (ticksPerSecond <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
		}
		_ticksPerSecond = ticksPerSecond;
	}

	public int GetTrackedSwapchainCount()
	{
		lock (_sync)
		{
			return _clocks.Count;
		}
	}

	public void RecordFrame(int processId, ulong swapchain, long timestamp)
	{
		lock (_sync)
		{
			if (!_clocks.TryGetValue((processId, swapchain), out SwapchainFrameClockState? clock))
			{
				clock = (_clocks[(processId, swapchain)] = new SwapchainFrameClockState());
			}
			clock.Append(timestamp);
		}
	}

	public void Clear()
	{
		lock (_sync)
		{
			_clocks.Clear();
		}
	}

	public void Remove(int processId, ulong swapchain)
	{
		lock (_sync)
		{
			_clocks.Remove((processId, swapchain));
		}
	}

	public long[] GetTimestamps(int processId, ulong swapchain, double seconds)
	{
		lock (_sync)
		{
			if (!_clocks.TryGetValue((processId, swapchain), out SwapchainFrameClockState? clock) || clock.Count == 0)
			{
				return Array.Empty<long>();
			}
			long windowStart = clock.LatestTimestamp - (long)(seconds * (double)_ticksPerSecond);
			List<long> timestamps = new List<long>(clock.Count);
			long lastTickBeforeWindow = long.MinValue;
			for (int index = 0; index < clock.Count; index++)
			{
				long timestamp = clock.GetTimestampAt(index);
				if (timestamp > windowStart)
				{
					timestamps.Add(timestamp);
				}
				else if (timestamp > lastTickBeforeWindow)
				{
					lastTickBeforeWindow = timestamp;
				}
			}
			if (lastTickBeforeWindow != long.MinValue)
			{
				timestamps.Add(lastTickBeforeWindow);
			}
			long[] sortedTimestamps = timestamps.ToArray();
			Array.Sort(sortedTimestamps);
			return sortedTimestamps;
		}
	}

	public FrameRate? MeasureFrameRate(IReadOnlyCollection<int> processIds, long now)
	{
		FrameRate? result = null;
		long staleBefore = now - (long)(5.0 * (double)_ticksPerSecond);
		lock (_sync)
		{
			List<(int, ulong)>? staleKeys = null;
			foreach (var (key, clock) in _clocks)
			{
				if (clock.LatestTimestamp < staleBefore)
				{
					(staleKeys ??= new List<(int, ulong)>()).Add(key);
				}
				else
				{
					if (!processIds.Contains(key.Pid))
					{
						continue;
					}
					double? rate = ComputeRate(clock, now);
					if (rate.HasValue)
					{
						double fps = rate.GetValueOrDefault();
						if (!result.HasValue || fps > result.Value.Fps)
						{
							result = new FrameRate(key.Pid, key.Swapchain, fps);
						}
					}
				}
			}
			if (staleKeys != null)
			{
				foreach (var staleKey in staleKeys)
				{
					_clocks.Remove(staleKey);
				}
			}
		}
		return result;
	}

	private double? ComputeRate(SwapchainFrameClockState state, long now)
	{
		long earliestWindowEnd = now - (long)(2.0 * (double)_ticksPerSecond);
		long windowEnd = Math.Max(state.LatestTimestamp, earliestWindowEnd);
		long windowStart = windowEnd - (long)(1.0 * (double)_ticksPerSecond);
		int frameCount = 0;
		long firstTimestamp = 0L;
		long lastTimestamp = 0L;
		for (int index = 0; index < state.Count; index++)
		{
			long timestamp = state.GetTimestampAt(index);
			if (timestamp > windowStart && timestamp <= windowEnd)
			{
				if (frameCount == 0 || timestamp < firstTimestamp)
				{
					firstTimestamp = timestamp;
				}
				if (frameCount == 0 || timestamp > lastTimestamp)
				{
					lastTimestamp = timestamp;
				}
				frameCount++;
			}
		}
		if (frameCount == 0)
		{
			return null;
		}
		double windowTicks = windowEnd - windowStart;
		if (frameCount == 1)
		{
			return (double)(frameCount * _ticksPerSecond) / windowTicks;
		}
		double spanTicks = lastTimestamp - firstTimestamp;
		if (spanTicks <= 0.0 || (spanTicks < 0.5 * (double)_ticksPerSecond && frameCount < 1024))
		{
			return (double)(frameCount * _ticksPerSecond) / windowTicks;
		}
		double meanIntervalTicks = spanTicks / (double)(frameCount - 1);
		double idleTicks = windowEnd - lastTimestamp;
		return (idleTicks > meanIntervalTicks) ? ((double)(frameCount * _ticksPerSecond) / (spanTicks + idleTicks)) : ((double)((frameCount - 1) * _ticksPerSecond) / spanTicks);
	}
}
