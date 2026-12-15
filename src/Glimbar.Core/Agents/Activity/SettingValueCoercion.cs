using System;

namespace Glimbar.Core.Agents.Activity;

public static class SettingValueCoercion
{
	public const double MaxSpeedMultiplier = 1.75;

	public static double CoerceSpeed(double value, int percent)
	{
		return Math.Clamp((value > 0.0) ? value : ((double)((percent > 0) ? percent : 100) / 100.0), 1.0, 1.75);
	}

	public static bool CoerceBool(bool? value, bool fallback)
	{
		return value ?? fallback;
	}

	public static float CoerceScale(float value, bool hiDpi)
	{
		if (!hiDpi)
		{
			return value;
		}
		return value * 2f;
	}
}
