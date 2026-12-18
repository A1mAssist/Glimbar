using System;
using SkiaSharp;

namespace Glimbar.Windowing;

internal static class WidgetGripPainter
{
	private static readonly SKColor Accent = new(10, 132, 255);

	internal static bool TryGetBounds(float width, float height, double scale, out SKRect bounds)
	{
		float dipScale = (float)Math.Clamp(scale, 0.5, 4.0);
		float margin = 4f * dipScale;
		float box = 22f * dipScale;
		float maxBox = Math.Max(0f, Math.Min(width, height) - margin * 2f);
		if (box > maxBox)
			box = maxBox;
		if (box < 12f * dipScale)
		{
			bounds = default;
			return false;
		}
		bounds = SKRect.Create(width - margin - box, height - margin - box, box, box);
		return true;
	}

	public static void Draw(SKCanvas canvas, float width, float height, double scale, bool active)
	{
		if (!TryGetBounds(width, height, scale, out SKRect bounds))
			return;
		float dipScale = (float)Math.Clamp(scale, 0.5, 4.0);
		float box = bounds.Width;
		float left = bounds.Left;
		float top = bounds.Top;
		float radius = 7f * dipScale;
		using var fill = new SKPaint
		{
			IsAntialias = true,
			Color = active ? new SKColor(8, 29, 54, 236) : new SKColor(22, 24, 29, 192)
		};
		canvas.DrawRoundRect(bounds, radius, radius, fill);
		using var border = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = Math.Max(1f, dipScale),
			Color = active ? Accent.WithAlpha(235) : SKColors.White.WithAlpha(84)
		};
		float inset = border.StrokeWidth / 2f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -inset, -inset), Math.Max(0f, radius - inset), Math.Max(0f, radius - inset), border);
		using var stroke = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeCap = SKStrokeCap.Round,
			StrokeWidth = 1.7f * dipScale,
			Color = active ? Accent.WithAlpha(255) : SKColors.White.WithAlpha(232)
		};
		float arrowStartX = left + box * 0.34f;
		float arrowStartY = top + box * 0.34f;
		float arrowEndX = left + box * 0.70f;
		float arrowEndY = top + box * 0.70f;
		canvas.DrawLine(arrowStartX, arrowStartY, arrowEndX, arrowEndY, stroke);
		canvas.DrawLine(arrowEndX, arrowEndY, arrowEndX - box * 0.24f, arrowEndY, stroke);
		canvas.DrawLine(arrowEndX, arrowEndY, arrowEndX, arrowEndY - box * 0.24f, stroke);
	}
}
