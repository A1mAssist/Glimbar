using System;

namespace Glimbar.Core.Media.Lyrics;

public static class PerformanceBudget
{
	public const double MaxFrameInterval = 5.0;

	public const int HighFrameCap = 83;

	public const int LowFrameCap = 250;

	public const double TargetRefreshRate = 60.0;

	public static double ClampFrameInterval(double interval, bool enforceBudget, string profile, bool isFocused, bool force = false)
	{
		if (!enforceBudget || (!force && !PerformanceProfile.IsLowRefreshProfile(profile, isFocused)))
		{
			return interval;
		}
		return Math.Min(interval, 5.0);
	}

	public static double GetQualityScale(bool reduced, string profile, bool isFocused)
	{
		return (reduced ? 0.5 : 1.0) * (PerformanceProfile.IsLowRefreshProfile(profile, isFocused) ? 0.5 : 1.0);
	}

	public static int GetFrameCap(string profile, bool isFocused, bool isSlim = false)
	{
		if (!PerformanceProfile.IsLowRefreshProfile(profile, isFocused) && (!isSlim || !(profile != "fluid")))
		{
			return 83;
		}
		return 250;
	}

	public static bool ShouldThrottle(string profile, bool isFocused, bool isSlim, double refreshRate)
	{
		if (refreshRate > 0.0 && !PerformanceProfile.IsLowRefreshProfile(profile, isFocused))
		{
			if (isSlim)
			{
				return profile == "fluid";
			}
			return true;
		}
		return false;
	}

	public static int GetTargetFrameRate(string profile, bool isFocused, bool isSlim, double refreshRate)
	{
		if (!ShouldThrottle(profile, isFocused, isSlim, refreshRate))
		{
			return GetFrameCap(profile, isFocused, isSlim);
		}
		return Math.Max(1, (int)Math.Floor(1000.0 / Math.Min(refreshRate, 60.0)));
	}

	public static double ClampStepInterval(double interval, string profile, bool isFocused, bool isSlim, double refreshRate)
	{
		if (!ShouldThrottle(profile, isFocused, isSlim, refreshRate))
		{
			return interval;
		}
		return Math.Max(interval, Math.Min(refreshRate, 60.0));
	}
}
