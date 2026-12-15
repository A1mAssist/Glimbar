using System;
using System.IO;
using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public record struct WallpaperColour(int Hue, int Saturation, int Brightness, int Contrast)
{
	public const int MinHue = -180;

	public const int MaxHue = 180;

	public const int MinSaturation = 0;

	public const int MaxSaturation = 200;

	public const int MinBrightness = -100;

	public const int MaxBrightness = 100;

	public static WallpaperColour Default => new(0, 100, 0, 100);

	public static WallpaperColour GetForWallpaper(string currentPath, string requestedPath, WallpaperColour current)
	{
		if (!string.Equals(Path.GetFullPath(NormalizePath(currentPath)), Path.GetFullPath(NormalizePath(requestedPath)), StringComparison.OrdinalIgnoreCase) || currentPath.Length <= 0)
		{
			return Default;
		}
		return current;
	}

	private static string NormalizePath(string path)
	{
		if (path.Length != 0)
		{
			return path;
		}
		return ".";
	}

	public bool IsPlain => this == Default;

	public WallpaperColour Clamped()
	{
		return new WallpaperColour(Math.Clamp(Hue, -180, 180), Math.Clamp(Saturation, 0, 200), Math.Clamp(Brightness, -100, 100), Math.Clamp(Contrast, 0, 200));
	}

	public int GetControlValue(ColourControl control)
	{
		return control switch
		{
			ColourControl.Hue => Hue,
			ColourControl.Saturation => Saturation,
			ColourControl.Brightness => Brightness,
			_ => Contrast,
		};
	}

	public static int ConvertSliderValue(ColourControl control, int rawValue, int min, int max, int fallback, float scale)
	{
		if (max <= min)
		{
			return fallback;
		}
		bool hasValidScale = scale > 0f && float.IsFinite(scale);
		double value;
		switch (control)
		{
			case ColourControl.Hue:
				value = (hasValidScale ? ((double)rawValue / (double)scale) : ((double)fallback + (double)rawValue / 180.0 * (double)((rawValue >= 0) ? (max - fallback) : (fallback - min))));
				break;
			case ColourControl.Contrast:
			case ColourControl.Saturation:
				if (fallback > 0)
				{
					value = (double)(fallback * rawValue) / 100.0;
				}
				else
				{
					value = (hasValidScale ? ((double)rawValue / 100.0 / (double)scale) : ((double)min + (double)((max - min) * rawValue) / 200.0));
				}
				break;
			default:
				value = (double)fallback + (double)rawValue / 100.0 * (double)((rawValue >= 0) ? (max - fallback) : (fallback - min));
				break;
		}
		return (int)Math.Round(Math.Clamp(value, min, max));
	}
}
