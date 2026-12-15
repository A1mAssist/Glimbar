using System;
using System.Diagnostics;

namespace Glimbar.Rendering;

public static class IslandClock
{
	public const double CycleSeconds = Math.PI * 200.0;

	private const double _baseTimeSeconds = 20.0;

	private static readonly Stopwatch _stopwatch = Stopwatch.StartNew();

	public static double FrameIntervalSeconds { get; set; } = 1.0 / 30.0;

	public static double? TimeOverrideSeconds { get; set; }

	public static bool IsPaused()
	{
		return !_stopwatch.IsRunning;
	}

	public static void SetPaused(bool paused)
	{
		if (paused)
		{
			_stopwatch.Stop();
		}
		else
		{
			_stopwatch.Start();
		}
	}

	public static float GetAnimationSeconds()
	{
		return (float)((TimeOverrideSeconds ?? (20.0 + _stopwatch.Elapsed.TotalSeconds)) % (Math.PI * 200.0));
	}
}
