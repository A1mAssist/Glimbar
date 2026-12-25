using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.App;

namespace Glimbar.Shell.Taskbar;

internal sealed class WallpaperStartGuard(Action trimWorkingSet)
{
	private sealed class WatchState(string reason)
	{
		public readonly string Reason = reason;

		public volatile bool StopRequested;

		public long FirstFrameAt;
	}

	private static readonly long StartupLimit = (long)ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_MB", 110, 0, 100000) << 20;
	private static readonly bool GuardRequested = Environment.GetEnvironmentVariable("GLIMBAR_WALL_GUARD_MB") != null;

	internal static bool Needed => StartupLimit > 0 && (ProcessMemoryReader.IsLowEndHardware || GuardRequested || ProcessMemoryReader.IsUnderPressure());

	private static readonly long AfterFrameLimit = (long)ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_AFTER_MB", 140, 0, 100000) << 20;

	private static readonly int IntervalMs = ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_LOOK_MS", 1, 1, 100);

	private static readonly int MaximumTrims = ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_MOST", 6, 1, 50);

	private static readonly int TrimSpacingMs = ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_APART_MS", 5, 0, 1000);

	private static readonly long WorkingSetCap = (long)ReadBoundedEnvironmentInt("GLIMBAR_WALL_GUARD_CAP_MB", 165, 0, 100000) << 20;

	private const int StartupTimeoutMs = 3000;

	private const int AfterFrameTimeoutMs = 2000;

	private WatchState? _current;

	private long _lastTrimAt;

	public bool WasTrimmedWithin(double milliseconds)
	{
		long lastTrim = Volatile.Read(ref _lastTrimAt);
		return lastTrim != 0 && WallpaperTiming.IsWithinTimeout(Stopwatch.GetElapsedTime(lastTrim).TotalMilliseconds, milliseconds);
	}

	public void Start(string reason)
	{
		Stop();
		if (!Needed) return;
		var state = new WatchState(reason);
		_current = state;
		var thread = new Thread(() => WatchMemory(state))
		{
			IsBackground = true,
			Name = "Wallpaper start guard",
			Priority = ThreadPriority.Highest
		};
		thread.Start();
	}

	public void MarkFirstFrame()
	{
		if (_current is { } state) Interlocked.CompareExchange(ref state.FirstFrameAt, Stopwatch.GetTimestamp(), 0);
	}

	public void Stop()
	{
		if (_current is { } state) state.StopRequested = true;
		_current = null;
	}

	private void WatchMemory(WatchState state)
	{
		nint timer = CreateWaitableTimerExW(0, null, 2u, 2031619u);
		long started = Stopwatch.GetTimestamp();
		long lastTrim = long.MinValue;
		long samples = 0L;
		long peakBytes = 0L;
		long previousBytes = 0L;
		long lastSample = 0L;
		long trimTicks = 0L;
		double longestGapMs = 0.0;
		bool justTrimmed = false;
		int trims = 0;
		double requiredGapMs = TrimSpacingMs;
		bool sampleImmediately = false;
		IDisposable? workingSetLimit = WorkingSetLimiter.TryLimitWorkingSet(WorkingSetCap);
		try
		{
			while (!state.StopRequested)
			{
				long now = Stopwatch.GetTimestamp();
				double totalMilliseconds = Stopwatch.GetElapsedTime(started, now).TotalMilliseconds;
				long firstFrameAt = Volatile.Read(in state.FirstFrameAt);
				if (firstFrameAt == 0L && totalMilliseconds > StartupTimeoutMs)
				{
					break;
				}
				double afterFrameMs = ((firstFrameAt == 0L) ? double.NaN : Math.Max(0.0, Stopwatch.GetElapsedTime(firstFrameAt, now).TotalMilliseconds));
				long limit = WallpaperTiming.SelectMemoryLimit(afterFrameMs, StartupLimit, AfterFrameLimit, AfterFrameTimeoutMs);
				if (limit <= 0)
				{
					break;
				}
				double sampleGapMs = ((lastSample == 0L) ? 0.0 : Stopwatch.GetElapsedTime(lastSample, now).TotalMilliseconds);
				if (!justTrimmed && sampleGapMs > longestGapMs)
				{
					longestGapMs = sampleGapMs;
				}
				justTrimmed = false;
				lastSample = now;
				long privateBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
				samples++;
				if (privateBytes > peakBytes)
				{
					peakBytes = privateBytes;
				}
				double sinceTrimMs = ((lastTrim == long.MinValue) ? double.PositiveInfinity : Stopwatch.GetElapsedTime(lastTrim, now).TotalMilliseconds);
				sampleImmediately = false;
				if (!state.StopRequested && WallpaperTiming.HasSustainedMemoryPressure(privateBytes, limit, trims, MaximumTrims, sinceTrimMs, requiredGapMs))
				{
					Volatile.Write(ref _lastTrimAt, now);
					trimWorkingSet();
					long trimCompleted = Stopwatch.GetTimestamp();
					Volatile.Write(ref _lastTrimAt, trimCompleted);
					long bytesAfterTrim = ProcessMemoryReader.GetPrivateWorkingSetBytes();
					trims++;
					lastTrim = trimCompleted;
					trimTicks += trimCompleted - now;
					justTrimmed = true;
					requiredGapMs = WallpaperTiming.ComputeMemorySlack(bytesAfterTrim, limit, TrimSpacingMs);
					sampleImmediately = requiredGapMs == 0.0;
					string firstFrame = double.IsNaN(afterFrameMs) ? "" : $", {afterFrameMs:0} ms after its first frame";
					string nextCheck = sampleImmediately ? ", still climbing: the next at once" : "";
					AppLogger.Log($"Memory: handed back at {privateBytes / 1048576.0:0} MB while the wallpaper's decoder starts ({state.Reason}{firstFrame}; " +
						$"{Stopwatch.GetElapsedTime(now, trimCompleted).TotalMilliseconds:0.0} ms to hand back, {totalMilliseconds:0} ms into the window, " +
						$"the look before read {previousBytes / 1048576.0:0} MB {sampleGapMs:0.0} ms earlier, figure after {bytesAfterTrim / 1048576.0:0} MB{nextCheck})");
				}
				previousBytes = privateBytes;
				if (!sampleImmediately)
				{
					WaitForGuardInterval(timer);
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Memory: the wallpaper's start guard stopped ({exception.GetType().Name}: {exception.Message})");
		}
		finally
		{
			workingSetLimit?.Dispose();
			if (timer != 0)
			{
				CloseHandle(timer);
			}
		}
		if (trims > 0 || ProcessMemoryReader.DebugEnabled)
		{
			double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
			double meanGapMs = ((samples > 0) ? ((elapsedMs - Stopwatch.GetElapsedTime(0L, trimTicks).TotalMilliseconds) / (double)samples) : 0.0);
			AppLogger.Log($"Memory: wallpaper start guard ({state.Reason}): {samples} looks, highest figure read {(double)peakBytes / 1048576.0:0} MB, handed back {trims} times in {elapsedMs:0} ms; gaps between looks: longest {longestGapMs:0.0} ms, mean {meanGapMs:0.0} ms (asked for {IntervalMs} ms)");
		}
	}

	private static void WaitForGuardInterval(nint timer)
	{
		long relativeTicks = (long)(-IntervalMs) * 10000L;
		if (timer != 0 && SetWaitableTimer(timer, ref relativeTicks, 0, 0, 0, false))
		{
			WaitForSingleObject(timer, 100u);
		}
		else
		{
			Thread.Sleep(IntervalMs);
		}
	}

	private static int ReadBoundedEnvironmentInt(string variable, int fallback, int minimum, int maximum)
	{
		if (!int.TryParse(Environment.GetEnvironmentVariable(variable)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
		{
			return fallback;
		}
		return Math.Clamp(result, minimum, maximum);
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWaitableTimerExW")]
	private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

	[DllImport("kernel32.dll", EntryPoint = "SetWaitableTimer")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint callback, nint state, [MarshalAs(UnmanagedType.Bool)] bool resume);

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
	private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CloseHandle(nint handle);
}
