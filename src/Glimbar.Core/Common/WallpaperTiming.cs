using System;

namespace Glimbar.Core.Common;

public static class WallpaperTiming
{
	public static bool HasSustainedMemoryPressure(long currentBytes, long limitBytes, int observedChecks, int requiredChecks, double secondsSinceAbove, double requiredSeconds)
	{
		if (limitBytes > 0 && currentBytes >= limitBytes && observedChecks < requiredChecks)
		{
			return secondsSinceAbove >= requiredSeconds;
		}
		return false;
	}

	public static double ComputeMemorySlack(long currentBytes, long limitBytes, double currentSlack)
	{
		if (limitBytes <= 0 || currentBytes < limitBytes)
		{
			return currentSlack;
		}
		return 0.0;
	}

	public static long SelectMemoryLimit(double msSinceLastFrame, long noFrameLimitBytes, long activeLimitBytes, double noFrameTimeoutMs)
	{
		if (!double.IsNaN(msSinceLastFrame))
		{
			if (!(msSinceLastFrame < noFrameTimeoutMs))
			{
				return 0L;
			}
			return activeLimitBytes;
		}
		return noFrameLimitBytes;
	}

	public static bool IsWithinTimeout(double elapsedSeconds, double timeoutSeconds)
	{
		if (elapsedSeconds >= 0.0)
		{
			return elapsedSeconds < timeoutSeconds;
		}
		return false;
	}

	public static long? ComputeWorkingSetCeiling(long privateBytes, long sharedBytes, long minimumBytes, long maximumBytes)
	{
		if (minimumBytes <= 0)
		{
			return null;
		}
		long ceilingBytes = Math.Max(0L, privateBytes - sharedBytes) + minimumBytes;
		if (ceilingBytes <= maximumBytes)
		{
			return null;
		}
		return ceilingBytes;
	}
}
