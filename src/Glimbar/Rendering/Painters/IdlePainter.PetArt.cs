using System;
using Glimbar.Core.Widgets.Data;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class IdlePainter
{
	private static readonly SKColor PetHeartColor = new SKColor(byte.MaxValue, 92, 126);
	private static readonly string[] PetHeartMask =
	[
		".##.##.",
		"#######",
		"#######",
		".#####.",
		"..###..",
		"...#..."
	];
	private static readonly string[] PetAlertMask =
	[
		"##",
		"##",
		"##",
		"..",
		"##",
		"##"
	];
	private static readonly string[] PetPlugMask = [".#.#.", ".#.#.", "#####", "#####", ".###.", "..#.."];
	private static readonly string[] PetCheckMask = ["......#", ".....##", "#...##.", "##.##..", ".###...", "..#...."];
	private enum PetPalettePart { Coat, Mark, Accent }

	private SKColor AdaptPetPartColor(int rgb, PetPalettePart part)
	{
		SKColor color = new((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
		if (Theme.LightSurface)
		{
			return IslandPaintColors.Blend(color, SKColors.Black, part switch
			{
				PetPalettePart.Mark => 0.56f,
				PetPalettePart.Accent => 0.18f,
				_ => 0.30f
			});
		}
		return part == PetPalettePart.Accent ? IslandPaintColors.Blend(color, SKColors.White, 0.12f) : color;
	}

	private SKColor AdaptPetEffectColor(SKColor color, float lightSurfaceBlend, float darkSurfaceBlend) =>
		Theme.LightSurface
			? IslandPaintColors.Blend(color, SKColors.Black, lightSurfaceBlend)
			: IslandPaintColors.Blend(color, SKColors.White, darkSurfaceBlend);

	private void DrawPetHoverSparkle(SKCanvas canvas, SKRect spriteBounds, bool facingRight, float pixelSize, float frameProgress, float opacity)
	{
		float unit = pixelSize * 0.5f;
		float twinkle = 0.64f + 0.36f * MathF.Sin(frameProgress * MathF.PI * 2f);
		byte alpha = (byte)Math.Clamp(196f * twinkle * opacity, 0f, 255f);
		_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
		float centerX = facingRight ? spriteBounds.Left + spriteBounds.Width * 0.72f : spriteBounds.Left + spriteBounds.Width * 0.28f;
		float left = MathF.Round((centerX - unit * 1.5f) / unit) * unit;
		float top = MathF.Round((spriteBounds.Top - unit * 3.5f) / unit) * unit;
		canvas.DrawRect(left + unit, top, unit, unit, _fillPaint);
		canvas.DrawRect(left, top + unit, unit, unit, _fillPaint);
		canvas.DrawRect(left + unit, top + unit, unit, unit, _fillPaint);
		canvas.DrawRect(left + unit * 2f, top + unit, unit, unit, _fillPaint);
		canvas.DrawRect(left + unit, top + unit * 2f, unit, unit, _fillPaint);
	}

	private void DrawPetSleepMarks(SKCanvas canvas, SKRect spriteBounds, float pixelSize, bool facingRight, float effectProgress, float opacity)
	{
		int eyeColumn = facingRight ? 14 : 1;
		float originX = spriteBounds.Left + eyeColumn * pixelSize;
		float unit = pixelSize * 0.5f;
		int cycle = Math.Min(2, (int)(Math.Clamp(effectProgress, 0f, 0.9999f) * 3f));
		for (int mark = 0; mark < 2; mark++)
		{
			int phase = (cycle + mark * 2) % 3;
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((208 - phase * 64) * opacity));
			float x = originX + (facingRight ? 1 : -1) * (mark * 3 + phase) * unit;
			float y = spriteBounds.Top + 2f * pixelSize - phase * pixelSize - mark * 3 * unit;
			canvas.DrawRect(x, y, unit * 3f, unit, _fillPaint);
			canvas.DrawRect(x + unit, y + unit, unit, unit, _fillPaint);
			canvas.DrawRect(x, y + unit * 2f, unit * 3f, unit, _fillPaint);
		}
	}

	private void DrawPetHearts(SKCanvas canvas, SKRect bounds, SKRect spriteBounds, bool facingRight, float pixelSize, float effectProgress, float opacity)
	{
		float unit = pixelSize * 0.5f;
		SKColor heartColor = AdaptPetEffectColor(PetHeartColor, 0.26f, 0.10f);
		float direction = facingRight ? 1f : -1f;
		float edgeX = facingRight ? spriteBounds.Right : spriteBounds.Left;
		float baseTop = spriteBounds.Top - unit;
		float topLimit = bounds.Top + unit;
		float riseRange = MathF.Max(0f, baseTop - topLimit);
		for (int index = 0; index < 2; index++)
		{
			float delay = index * 0.16f;
			if (effectProgress < delay)
				continue;
			float phase = Math.Clamp((effectProgress - delay) / (1f - delay), 0f, 1f);
			float fadeIn = Math.Clamp(phase / 0.14f, 0f, 1f);
			float fadeOut = 1f - Math.Clamp((phase - 0.52f) / 0.48f, 0f, 1f);
			float fade = fadeIn * fadeOut;
			if (fade <= 0.01f)
				continue;
			float eased = 1f - (1f - phase) * (1f - phase);
			float rise = MathF.Min(5f * eased, riseRange);
			float sway = MathF.Sin(phase * MathF.PI * 1.5f + index * 1.4f) * 1.6f;
			float centerX = edgeX + direction * (index == 0 ? 1.5f : 6f) + sway;
			float top = MathF.Max(topLimit, baseTop - rise);
			float left = Math.Clamp(centerX - unit * 3.5f, bounds.Left + unit, bounds.Right - unit * 8f);
			left = MathF.Round(left / unit) * unit;
			float snappedTop = MathF.Round(top / unit) * unit;
			_fillPaint.Color = heartColor.WithAlpha((byte)Math.Clamp(236f * fade * opacity, 0f, 255f));
			DrawPetPixelGlyph(canvas, PetHeartMask, left, snappedTop, unit);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)Math.Clamp(220f * fade * opacity, 0f, 255f));
			canvas.DrawRect(left + unit, snappedTop + unit, unit, unit, _fillPaint);
		}
	}

	private void DrawPetAlertMark(SKCanvas canvas, SKRect bounds, SKRect spriteBounds, PetPose pose, float pixelSize, float opacity)
	{
		float effectProgress = pose.EffectProgress;
		float fadeIn = Math.Clamp(effectProgress / 0.12f, 0f, 1f);
		float fadeOut = 1f - Math.Clamp((effectProgress - 0.78f) / 0.22f, 0f, 1f);
		float fade = fadeIn * fadeOut;
		if (fade <= 0.01f)
			return;
		float unit = pixelSize * 0.5f;
		var (mask, ink) = pose.Effect switch
		{
			PetEffect.Device => (PetPlugMask, _connectivityBlue),
			PetEffect.Completed => (PetCheckMask, _successGreen),
			_ => (PetAlertMask, _warningOrange)
		};
		SKColor color = AdaptPetEffectColor(ink, 0.36f, 0.06f);
		_fillPaint.Color = color.WithAlpha((byte)Math.Clamp(244f * fade * opacity, 0f, 255f));
		float bob = MathF.Sin(effectProgress * MathF.PI * 3f) * 1.5f;
		float centerX = pose.FacingRight ? spriteBounds.Right + 4f : spriteBounds.Left - 4f;
		float inset = mask[0].Length * unit / 2f + 3f;
		centerX = Math.Clamp(centerX, bounds.Left + inset, MathF.Max(bounds.Left + inset, bounds.Right - inset));
		float top = MathF.Max(bounds.Top + 4f, spriteBounds.Top + 2f) + bob;
		float left = MathF.Round(centerX / unit - mask[0].Length / 2f) * unit;
		float snappedTop = MathF.Round(top / unit) * unit;
		DrawPetPixelGlyph(canvas, mask, left, snappedTop, unit);
	}

	private void DrawPetPixelGlyph(SKCanvas canvas, string[] mask, float left, float top, float unit)
	{
		for (int row = 0; row < mask.Length; row++)
		{
			string pixels = mask[row];
			for (int column = 0; column < pixels.Length; column++)
			{
				if (pixels[column] != '#')
					continue;
				canvas.DrawRect(left + column * unit, top + row * unit, unit, unit, _fillPaint);
			}
		}
	}
}
