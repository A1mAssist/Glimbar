using System;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering.Painters;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKRoundRect? _roundedClip;

	private static void DrawRoundRect(SKCanvas canvas, SKRect rect, float radius, SKPaint paint) =>
		canvas.DrawRoundRect(rect, radius, radius, paint);

	private void ClipRoundRect(SKCanvas canvas, SKRect rect, float radius)
	{
		// Skia copies the clip into the canvas state. Only the call needs the wrapper.
		_roundedClip ??= new SKRoundRect();
		_roundedClip.SetRect(rect, radius, radius);
		canvas.ClipRoundRect(_roundedClip, SKClipOperation.Intersect, antialias: true);
	}

	private static int GetPaletteSeed(string text) => IslandPaintColors.PaletteSeed(text);

	private static SKColor BlendColor(SKColor fromColor, SKColor toColor, float amount) =>
		IslandPaintColors.Blend(fromColor, toColor, amount);

	private void DrawCloseIcon(SKCanvas canvas, float x, float y, float radius, SKColor fromColor)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, x, y, radius * 3.6f, fromColor);
	}

	private static string FormatRelativeTime(DateTimeOffset time)
	{
		TimeSpan age = DateTimeOffset.Now - time;
		if (age.TotalMinutes < 1) return GlimbarLocalization.Translate("now");
		if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m";
		if (age.TotalDays < 1) return $"{(int)age.TotalHours}h";
		return $"{(int)age.TotalDays}d";
	}

}
