using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	private static readonly float BranchAngle = MathF.Atan2(0.28f, 0.24f) * 180f / MathF.PI;
	private static readonly float BranchLength = MathF.Sqrt(0.28f * 0.28f + 0.24f * 0.24f);

	public static void DrawSnowflake(SKCanvas canvas, SKPaint paint, float x, float y, float radius, float rotationDegrees, SKColor color)
	{
		// Filled capsules keep the round caps and overlapping strokes, but batch as GPU round rects.
		float stroke = MathF.Max(0.8f, radius * 0.16f);
		float cap = stroke / 2f;
		SKRect stem = new(-cap, -radius - cap, cap, cap);
		SKRect branch = new(-cap, -radius * BranchLength - cap, cap, cap);
		canvas.Save();
		canvas.Translate(x, y);
		canvas.RotateDegrees(rotationDegrees);
		paint.Style = SKPaintStyle.Fill;
		paint.Color = color;
		for (int arm = 0; arm < 6; arm++)
		{
			canvas.DrawRoundRect(stem, cap, cap, paint);
			canvas.Save();
			canvas.Translate(0f, -radius * 0.6f);
			canvas.RotateDegrees(-BranchAngle);
			canvas.DrawRoundRect(branch, cap, cap, paint);
			canvas.RotateDegrees(2f * BranchAngle);
			canvas.DrawRoundRect(branch, cap, cap, paint);
			canvas.Restore();
			canvas.RotateDegrees(60f);
		}
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = stroke;
		paint.StrokeCap = SKStrokeCap.Round;
		canvas.Restore();
	}
}
