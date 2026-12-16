using System;
using Glimbar.Windowing;
using Glimbar.Scene;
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

	private static int GetPaletteSeed(string text)
	{
		int hash = 17;
		foreach (char character in text)
		{
			hash = hash * 31 + character;
		}
		return hash;
	}

	private static SKColor BlendColor(SKColor fromColor, SKColor toColor, float amount)
	{
		return new SKColor((byte)((float)(int)fromColor.Red + (float)(toColor.Red - fromColor.Red) * amount), (byte)((float)(int)fromColor.Green + (float)(toColor.Green - fromColor.Green) * amount), (byte)((float)(int)fromColor.Blue + (float)(toColor.Blue - fromColor.Blue) * amount), fromColor.Alpha);
	}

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

	private void DrawUsageBar(SKCanvas canvas, float left, float right, float centerY, float fraction, float opacity, bool unavailable)
	{
		SKRect rect = new SKRect(left, centerY - 2f, right, centerY + 2f);
		_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
		DrawRoundRect(canvas, rect, 2f, _fillPaint);
		if (!unavailable && !(fraction <= 0.005f))
		{
			SKColor color;
			if (fraction > 0.9f)
			{
				color = _removeRed;
			}
			else
			{
				color = ((fraction > 0.7f) ? _pinOrange : GetAccentColor());
			}
			_fillPaint.Color = color.WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, new SKRect(left, rect.Top, left + rect.Width * Math.Clamp(fraction, 0f, 1f), rect.Bottom), 2f, _fillPaint);
		}
	}

	private float MeasureOverlayLabelWidth(string label)
	{
		return MeasureTextWidth(_captionFont, label) + 4f;
	}
}
