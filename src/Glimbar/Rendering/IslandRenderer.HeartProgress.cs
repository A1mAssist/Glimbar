using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static SKPath GetHeartPath()
	{
		SKPath heartPath = SKPath.ParseSvgPathData("M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z");
		SKMatrix transform = SKMatrix.CreateTranslation(-12f, -12f);
		heartPath.Transform(in transform);
		_ = heartPath.Bounds;
		_ = heartPath.TightBounds;
		return heartPath;
	}

	private void DrawHeart(SKCanvas canvas, float centerX, float centerY, float size, SKColor color, bool filled)
	{
		canvas.Save();
		canvas.Translate(centerX, centerY);
		canvas.Scale(size / 24f);
		if (filled)
		{
			_fillPaint.Shader = null;
			_fillPaint.Color = color;
			canvas.DrawPath(HeartPath, _fillPaint);
		}
		else
		{
			_hairlineStrokePaint.StrokeWidth = 2.2f;
			_hairlineStrokePaint.Color = color;
			canvas.DrawPath(HeartPath, _hairlineStrokePaint);
		}
		canvas.Restore();
	}

	private void DrawHeartProgress(BarFrame frame)
	{
		SKCanvas canvas = frame.Canvas;
		int heartCount = Math.Max(2, (int)(frame.Width / 11f));
		float spacing = frame.Width / (float)(heartCount - 1);
		int playedCount = (int)MathF.Round(frame.Progress * (float)(heartCount - 1));
		for (int index = 0; index < heartCount; index++)
		{
			float x = frame.Left + (float)index * spacing;
			float hover = ((frame.HoverX >= 0f) ? (MathF.Exp(0f - MathF.Pow((x - frame.Left - frame.HoverX) / 16f, 2f)) * frame.Hover) : 0f);
			bool played = index < playedCount;
			float lift = (played ? (MathF.Sin(frame.Seconds * 4f - (float)index * 0.5f) * 1.4f * _playingAmount) : 0f);
			float scale = 1f + hover * 0.6f;
			if (index == playedCount)
			{
				float pulse = 1f + 0.18f * MathF.Max(0f, MathF.Sin(frame.Seconds * 7.5f)) * _playingAmount;
				DrawHeart(canvas, x, frame.Cy, 10.5f * pulse * scale, GetForegroundColor().WithAlpha((byte)(255f * frame.Alpha)), true);
			}
			else if (played)
			{
				DrawHeart(canvas, x, frame.Cy + lift, 7.5f * scale, frame.Color, true);
			}
			else
			{
				DrawHeart(canvas, x, frame.Cy, 7.5f * scale, GetProgressTrackColor((byte)(64f + 64f * hover), frame.Alpha), false);
			}
		}
	}
}
