using System;

namespace Glimbar.Core.Deck.Protocol;

public static class PercentMath
{
	public const int MinimumSupportedBuild = 26100;

	public static bool IsSupportedWindowsBuild(int buildNumber)
	{
		return buildNumber >= 26100;
	}

	public static double? SelectValue(bool preferSecond, double? primary, double? fallback)
	{
		if (!preferSecond)
		{
			return primary ?? fallback;
		}
		return fallback;
	}

	public static double? ClampPercent(double value)
	{
		if (!double.IsFinite(value) || !(value >= 0.0))
		{
			return null;
		}
		return Math.Min(value, 100.0);
	}

	public static double? UsedPercent(ulong used, ulong partA, ulong partB)
	{
		ulong totalTicks = partA + partB;
		if (totalTicks == 0L || used > totalTicks)
		{
			return null;
		}
		return Math.Clamp(100.0 * (double)(totalTicks - used) / (double)totalTicks, 0.0, 100.0);
	}

	public static double RemainingPercent(ulong total, ulong used)
	{
		if (total == 0L)
		{
			return 0.0;
		}
		ulong remaining = ((used >= total) ? 0 : (total - used));
		return 100.0 * (double)remaining / (double)total;
	}
}
