using System;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public static SKColor GetForegroundColor() => _lightSurface ? _fallbackBackground : LightInk;
	public static SKColor GetInvertedForegroundColor() => _lightSurface ? LightInk : DarkInk;
	private static SKColor GetContrastColor() => _lightSurface ? SKColors.Black : SKColors.White;
	private static SKColor GetTrackTitleColor() => GetForegroundColor();
	private static SKColor GetSecondaryTextColor() => GetForegroundColor().WithAlpha(153);
	private static SKColor GetTrackBackgroundColor() => GetContrastColor().WithAlpha(51);
	private static void ApplyThemePalette(ThemePalette theme) => _lightSurface = theme.LightSurface;

	private SKColor GetMutedTextColor(int alpha, float opacity)
	{
		if (HighContrast) alpha = Math.Max(alpha, 224);
		else if (Theme.Chroma != null) alpha = Math.Min(224, alpha * 3 / 2);
		return GetForegroundColor().WithAlpha((byte)(alpha * opacity));
	}

	private SKPaint GetSolidPaintForColor(SKColor color)
	{
		_solidPaint.Color = color;
		return _solidPaint;
	}

	private SKPaint GetGlowPaintForColor(float blurRadius, SKColor color)
	{
		int radiusKey = Math.Max(1, (int)MathF.Round(blurRadius * 4f));
		if (!_glowMaskFilterCache.TryGetValue(radiusKey, out var value))
		{
			if (_glowMaskFilterCache.Count >= 64)
			{
				DisposeGlowMaskFilters();
			}
			value = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)radiusKey / 4f);
			_glowMaskFilterCache[radiusKey] = value;
		}
		_glowPaint.MaskFilter = value;
		_glowPaint.Color = color;
		return _glowPaint;
	}

	private void DisposeGlowMaskFilters()
	{
		_glowPaint.MaskFilter = null;
		foreach (SKMaskFilter value in _glowMaskFilterCache.Values)
		{
			value.Dispose();
		}
		_glowMaskFilterCache.Clear();
	}

	private SKColor GetAccentColor() => Theme.Accent;
}
