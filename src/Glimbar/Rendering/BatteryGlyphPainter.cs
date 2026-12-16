using System;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class BatteryGlyphPainter
{
	internal static readonly SKColor ChargeFill = new(159, 216, 159);

	public static void Draw(SKCanvas canvas, SKPoint center, float scale, int percent, bool powered,
		SKColor outlineColor, SKColor chargeFillColor, SKColor boltBackdrop, SKPaint fillPaint, SKPaint strokePaint)
	{
		percent = Math.Clamp(percent, 0, 100);
		var outer = SKRect.Create(center.X - 8.2f * scale, center.Y - 4.7f * scale, 16.4f * scale, 9.4f * scale);
		var rim = SKRect.Inflate(outer, -0.7f * scale, -0.7f * scale);
		var inner = SKRect.Inflate(outer, -2.3f * scale, -2.3f * scale);
		float fraction = percent / 100f;
		if (fraction > 0f)
		{
			var clip = new SKRoundRect();
			clip.SetRect(inner, 1.3f * scale, 1.3f * scale);
			int saved = canvas.Save();
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
			fillPaint.Style = SKPaintStyle.Fill;
			fillPaint.Color = powered ? chargeFillColor : outlineColor;
			canvas.DrawRect(SKRect.Create(inner.Left, inner.Top, inner.Width * fraction, inner.Height), fillPaint);
			canvas.RestoreToCount(saved);
		}

		strokePaint.Color = outlineColor;
		strokePaint.StrokeWidth = 1.4f * scale;
		strokePaint.Style = SKPaintStyle.Stroke;
		strokePaint.StrokeCap = SKStrokeCap.Round;
		strokePaint.StrokeJoin = SKStrokeJoin.Round;
		strokePaint.IsAntialias = true;
		canvas.DrawRoundRect(rim, 2.5f * scale, 2.5f * scale, strokePaint);
		fillPaint.Style = SKPaintStyle.Fill;
		fillPaint.Color = outlineColor;
		canvas.DrawRoundRect(SKRect.Create(outer.Right + 1.2f * scale, center.Y - 2.1f * scale, 1.9f * scale, 4.2f * scale),
			0.95f * scale, 0.95f * scale, fillPaint);

		if (!powered)
		{
			return;
		}

		using var builder = new SKPathBuilder();
		builder.MoveTo(center.X + 0.6f * scale, center.Y - 7.1f * scale);
		builder.LineTo(center.X - 2.6f * scale, center.Y - 1.9f * scale);
		builder.LineTo(center.X - 0.3f * scale, center.Y - 1.9f * scale);
		builder.LineTo(center.X - 0.9f * scale, center.Y + 3.2f * scale);
		builder.LineTo(center.X + 2.8f * scale, center.Y - 2.4f * scale);
		builder.LineTo(center.X + 0.4f * scale, center.Y - 2.4f * scale);
		builder.Close();
		using SKPath bolt = builder.Detach();
		strokePaint.Color = boltBackdrop;
		strokePaint.StrokeWidth = 1.2f * scale;
		canvas.DrawPath(bolt, strokePaint);
		fillPaint.Color = outlineColor;
		canvas.DrawPath(bolt, fillPaint);
	}
}
