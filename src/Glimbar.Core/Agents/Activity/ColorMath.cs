using System;

namespace Glimbar.Core.Agents.Activity;

public static class ColorMath
{
	public static double GetLuminance(RgbColor color)
	{
		return 0.2126 * ToLinear(color.R) + 0.7152 * ToLinear(color.G) + 0.0722 * ToLinear(color.B);
	}

	public static double GetContrastRatio(RgbColor foreground, RgbColor background)
	{
		double foregroundLuminance = GetLuminance(foreground) + 0.05;
		double backgroundLuminance = GetLuminance(background) + 0.05;
		if (!(foregroundLuminance > backgroundLuminance))
		{
			return backgroundLuminance / foregroundLuminance;
		}
		return foregroundLuminance / backgroundLuminance;
	}

	public static RgbColor Blend(RgbColor from, RgbColor targetColor, double amount)
	{
		return new RgbColor((byte)Math.Round((double)(int)from.R + (double)(targetColor.R - from.R) * amount), (byte)Math.Round((double)(int)from.G + (double)(targetColor.G - from.G) * amount), (byte)Math.Round((double)(int)from.B + (double)(targetColor.B - from.B) * amount));
	}

	private static double ToLinear(byte channel)
	{
		double normalizedChannel = (double)(int)channel / 255.0;
		if (!(normalizedChannel <= 0.04045))
		{
			return Math.Pow((normalizedChannel + 0.055) / 1.055, 2.4);
		}
		return normalizedChannel / 12.92;
	}
}
