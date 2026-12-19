using System;
using Glimbar.Core.Media;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class VolumeGlyphPainter
{
	internal static void Draw(SKCanvas canvas, VolumeGlyphTransition glyph, float centerX, float centerY,
		float size, SKColor color)
	{
		SKRect bounds = SKRect.Create(centerX - size / 2f, centerY - size / 2f, size, size);
		DrawLayer(canvas, GlimbarIcon.VolumeX, bounds, color, glyph.SilentWeight);
		DrawLayer(canvas, GlimbarIcon.Volume1, bounds, color, glyph.LowWeight);
		DrawLayer(canvas, GlimbarIcon.Volume, bounds, color, glyph.HighWeight);
	}

	private static void DrawLayer(SKCanvas canvas, GlimbarIcon icon, SKRect bounds, SKColor color, float weight)
	{
		if (weight <= 0.003f)
		{
			return;
		}
		byte alpha = (byte)Math.Clamp((int)MathF.Round(color.Alpha * weight), 0, 255);
		if (alpha == 0)
		{
			return;
		}
		IconPainter.DrawIconInBoundsDirect(canvas, icon, bounds, color.WithAlpha(alpha));
	}
}
