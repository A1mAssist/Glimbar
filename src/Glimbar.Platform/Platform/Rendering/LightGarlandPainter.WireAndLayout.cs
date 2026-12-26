using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	[ThreadStatic]
	private static SKPaint? _wirePaint;

	public static List<BulbPlace> LayoutBulbs(IReadOnlyList<SKPoint> anchors, float sag, int bulbsPerSpan)
	{
		List<BulbPlace> bulbs = new List<BulbPlace>();
		LayoutBulbs(anchors, sag, bulbsPerSpan, bulbs);
		return bulbs;
	}

	internal static void LayoutBulbs(IReadOnlyList<SKPoint> anchors, float sag, int bulbsPerSpan, List<BulbPlace> bulbs)
	{
		bulbs.Clear();
		for (int span = 0; span + 1 < anchors.Count; span++)
		{
			for (int slot = 0; slot < bulbsPerSpan; slot++)
			{
				float t = ((float)slot + 0.5f) / (float)bulbsPerSpan;
				var (point, slope) = SampleWire(anchors[span], anchors[span + 1], sag, t);
				bulbs.Add(new BulbPlace(bulbs.Count, point, slope));
			}
		}
	}

	public static void DrawWire(SKCanvas canvas, IReadOnlyList<SKPoint> anchors, float sag, float strokeWidth, float opacity)
	{
		if (anchors.Count < 2 || opacity <= 0.01f)
		{
			return;
		}
		using SKPath? wirePath = CreateWirePath(anchors, sag);
		if (wirePath is not null)
		{
			DrawWire(canvas, wirePath, strokeWidth, opacity);
		}
	}

	public static SKPath? CreateWirePath(IReadOnlyList<SKPoint> anchors, float sag)
	{
		if (anchors.Count < 2)
		{
			return null;
		}
		var wire = new SKPath();
		UpdateWirePath(wire, anchors, sag);
		return wire;
	}

	internal static void UpdateWirePath(SKPath wire, IReadOnlyList<SKPoint> anchors, float sag)
	{
#pragma warning disable CS0618 // Reuse the same native path during expansion.
		wire.Rewind();
		wire.MoveTo(anchors[0]);
		for (int index = 0; index + 1 < anchors.Count; index++)
		{
			SKPoint start = anchors[index];
			SKPoint end = anchors[index + 1];
			wire.QuadTo((start.X + end.X) / 2f, (start.Y + end.Y) / 2f + 2f * sag, end.X, end.Y);
		}
#pragma warning restore CS0618
	}

	public static void DrawWire(SKCanvas canvas, SKPath wirePath, float strokeWidth, float opacity)
	{
		if (opacity <= 0.01f)
		{
			return;
		}
		SKPaint paint = _wirePaint ??= CreatePaint();
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = strokeWidth;
		paint.StrokeCap = SKStrokeCap.Round;
		paint.Color = WireColor.WithAlpha((byte)(230f * Clamp01(opacity)));
		canvas.DrawPath(wirePath, paint);
	}

	private static (SKPoint Point, float Slope) SampleWire(SKPoint start, SKPoint end, float sag, float t)
	{
		SKPoint control = new SKPoint((start.X + end.X) / 2f, (start.Y + end.Y) / 2f + 2f * sag);
		float u = 1f - t;
		SKPoint point = new SKPoint(
			u * u * start.X + 2f * u * t * control.X + t * t * end.X,
			u * u * start.Y + 2f * u * t * control.Y + t * t * end.Y);
		float dx = 2f * u * (control.X - start.X) + 2f * t * (end.X - control.X);
		float dy = 2f * u * (control.Y - start.Y) + 2f * t * (end.Y - control.Y);
		return (Point: point, Slope: (MathF.Abs(dx) < 0.001f) ? 0f : (dy / dx));
	}
}
