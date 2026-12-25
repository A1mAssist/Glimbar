using System;

namespace Glimbar.Core.Media.Lyrics;

public static class PerformanceProfile
{
	public const string Fluid = "fluid";

	public const string Balanced = "balanced";

	public const string Saver = "saver";

	public const string BalancedDefault = "balanced";

	private const double _referenceFrameRate = 61.0;

	public static int GetFrameStepCount(string profile, double refreshRate, bool isFocused, bool forceHighRefresh = false)
	{
		if ((!forceHighRefresh && !UsesCappedFrameRate(profile, isFocused)) || refreshRate <= 61.0 || double.IsNaN(refreshRate))
		{
			return 1;
		}
		return Math.Clamp((int)Math.Ceiling(refreshRate / 61.0), 1, 4);
	}

	public static double GetFrameInterval(string profile, bool isLowPower = false)
	{
		if (isLowPower)
		{
			return 0.05;
		}
		double result;
		if (profile == "fluid")
		{
			result = 1.0 / 60.0;
		}
		else
		{
			result = ((!(profile == "saver")) ? (1.0 / 30.0) : 0.05);
		}
		return result;
	}

	public static double GetFrameBudgetMs(string profile, double refreshRate, int steps, bool fullscreen, bool interactive)
	{
		double displayMs = 1000.0 * steps / refreshRate;
		return interactive ? displayMs : Math.Max(displayMs, GetFrameInterval(profile, fullscreen) * 1000);
	}

	public static bool ShouldSkipFrame(bool isBusy, bool needsRender)
	{
		if (!isBusy)
		{
			return !needsRender;
		}
		return false;
	}

	private static bool UsesCappedFrameRate(string profile, bool fallback)
	{
		return IsLowRefreshProfile(profile, fallback);
	}

	public static bool IsLowRefreshProfile(string profile, bool fallback)
	{
		if (!(profile == "fluid"))
		{
			if (profile == "saver")
			{
				return true;
			}
			return fallback;
		}
		return false;
	}
}
