using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	public static void DrawSnowflake(SKCanvas canvas, SKPaint paint, float x, float y, float radius, float rotationDegrees, SKColor color)
	{
		canvas.Save();
		canvas.Translate(x, y);
		canvas.RotateDegrees(rotationDegrees);
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = MathF.Max(0.8f, radius * 0.16f);
		paint.StrokeCap = SKStrokeCap.Round;
		paint.Color = color;
		for (int arm = 0; arm < 6; arm++)
		{
			canvas.DrawLine(0f, 0f, 0f, 0f - radius, paint);
			canvas.DrawLine(0f, (0f - radius) * 0.6f, (0f - radius) * 0.28f, (0f - radius) * 0.84f, paint);
			canvas.DrawLine(0f, (0f - radius) * 0.6f, radius * 0.28f, (0f - radius) * 0.84f, paint);
			canvas.RotateDegrees(60f);
		}
		canvas.Restore();
	}
}
