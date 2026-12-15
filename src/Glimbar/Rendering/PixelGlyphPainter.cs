using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Rendering;

public static class PixelGlyphPainter
{
	[StructLayout(LayoutKind.Auto)]
	internal struct GlyphPathGroup
	{
		public SKPathBuilder Strokes;

		public List<SKPath> Polygons;
	}

	private static readonly Dictionary<char, (SKPath Path, float Width)> Glyphs = new();

	public static (SKPath Path, float Width) GetGlyph(char character)
	{
		lock (Glyphs)
		{
			if (Glyphs.TryGetValue(character, out var cached))
			{
				return cached;
			}
			using var builder = new SKPathBuilder();
			var polygons = new List<SKPath>();
			float width = BuildGlyphPathsAndGetWidth(character, builder, polygons);
			using var strokes = builder.Detach();
			using var paint = new SKPaint
			{
				Style = SKPaintStyle.Stroke,
				StrokeWidth = 0.145f,
				StrokeCap = SKStrokeCap.Butt,
				StrokeJoin = SKStrokeJoin.Miter,
				StrokeMiter = 12f,
				IsAntialias = true
			};
			paint.GetFillPath(strokes, builder);
			using var filled = builder.Detach();
			SKPath outline = filled.Simplify() ?? new SKPath(filled);
			try
			{
				foreach (var polygon in polygons)
				{
					var union = outline.Op(polygon, SKPathOp.Union);
					if (union is null || ReferenceEquals(union, outline)) continue;
					outline.Dispose();
					outline = union;
				}
				builder.AddRect(new SKRect(-1f, 0f, width + 1f, 1f));
				using var clip = builder.Detach();
				var glyph = outline.Op(clip, SKPathOp.Intersect) ?? new SKPath();
				return Glyphs[character] = (glyph, width);
			}
			finally
			{
				outline.Dispose();
				foreach (var polygon in polygons) polygon.Dispose();
			}
		}
	}

	public static float MeasureText(string text, float size, float tracking)
	{
		return text.Sum((char character) => GetGlyph(character).Width) * size + tracking * (float)Math.Max(0, text.Length - 1);
	}

	public static void DrawText(SKCanvas canvas, string text, float x, float baseline, float size, float tracking, SKPaint paint)
	{
		for (int index = 0; index < text.Length; index++)
		{
			var (path, width) = GetGlyph(text[index]);
			canvas.Save();
			canvas.Translate(x, baseline - size);
			canvas.Scale(size);
			canvas.DrawPath(path, paint);
			canvas.Restore();
			x += width * size + tracking;
		}
	}

	public static void AppendTextPath(SKPath destination, string text, float x, float baseline, float size, float tracking)
	{
		if (text.Length == 0) return;
		using var builder = new SKPathBuilder(destination);
		foreach (char character in text)
		{
			var (glyph, width) = GetGlyph(character);
			var placement = SKMatrix.CreateScaleTranslation(size, size, x, baseline - size);
			builder.AddPath(glyph, in placement);
			x += width * size + tracking;
		}

		// Keep the caller's path instance, including any contours it already held.
		using var result = builder.Detach();
		var identity = SKMatrix.Identity;
		result.Transform(in identity, destination);
	}

	private static float BuildGlyphPathsAndGetWidth(char character, SKPathBuilder strokes, List<SKPath> polygons)
	{
		GlyphPathGroup group = default;
		group.Strokes = strokes;
		group.Polygons = polygons;
		switch (character)
		{
			case 'I':
				AddVerticalLine(0.0725f, ref group);
				return 0.145f;
			case 'T':
				AddClosedPolygon(new float[8] { 0f, 0f, 0.88f, 0f, 0.71f, 0.145f, 0.17f, 0.145f }, ref group);
				AddLineSegment(0.44f, 0.0725f, 0.44f, 1.1f, ref group);
				return 0.88f;
			case 'H':
				AddVerticalLine(0.8075f, ref group);
				AddLineSegment(0.0725f, 0.4275f, 0.0725f, 1.1f, ref group);
				AddLineSegment(0.0725f, 0.5f, 0.8075f, 0.5f, ref group);
				return 0.88f;
			case 'E':
				AddLineSegment(0f, 0.0725f, 0.68f, 0.0725f, ref group);
				AddLineSegment(0.03f, 0.5f, 0.68f, 0.5f, ref group);
				AddHorizontalBandWithTopLeftInset(0f, 0.68f, 0.855f, ref group);
				return 0.68f;
			case 'F':
				AddHorizontalBandWithBottomLeftInset(0f, 0.72f, 0f, ref group);
				AddLineSegment(0f, 0.5f, 0.6048f, 0.5f, ref group);
				AddLineSegment(0.0725f, 0.4275f, 0.0725f, 1.1f, ref group);
				return 0.72f;
			case 'O':
				group.Strokes.AddCircle(0.5f, 0.5f, 0.4275f);
				return 1f;
			case 'D':
				AddHorizontalBandWithBottomLeftInset(0f, 0.33999997f, 0f, ref group);
				AddHorizontalBandWithTopLeftInset(0f, 0.33999997f, 0.855f, ref group);
				AddArcSegment(0.33999997f, 0.5f, 0.4275f, -90f, 180f, false, ref group);
				return 0.84f;
			case 'U':
				group.Strokes.MoveTo(0.0725f, -0.1f);
				group.Strokes.LineTo(0.0725f, 0.57f);
				AddArcSegment(0.43f, 0.57f, 0.35750002f, 180f, -180f, true, ref group);
				group.Strokes.LineTo(0.7875f, 0.36f);
				return 0.86f;
			case 'S':
				group.Strokes.MoveTo(0.51625f, 0.0725f);
				group.Strokes.LineTo(0.29625002f, 0.0725f);
				AddArcSegment(0.29625002f, 0.29625002f, 0.22375001f, -90f, -180f, true, ref group);
				group.Strokes.LineTo(87f / 160f, 0.48000002f);
				AddArcSegment(87f / 160f, 0.70375f, 0.22375001f, -90f, 180f, true, ref group);
				group.Strokes.LineTo(0.32375f, 0.9275f);
				return 0.84f;
			case 'R':
				AddHorizontalBandWithBottomLeftInset(0f, 0.58375f, 0f, ref group);
				AddArcSegment(0.58375f, 0.28625f, 0.21375f, -90f, 180f, false, ref group);
				group.Strokes.LineTo(0.0725f, 0.5f);
				AddLineSegment(0.0725f, 0.4275f, 0.0725f, 1.1f, ref group);
				AddClosedPolygon(new float[8] { 0.38f, 0.5f, 0.552f, 0.5f, 0.9f, 1f, 0.728f, 1f }, ref group);
				return 0.9f;
			case 'A':
				AddClosedPolygon(new float[8] { 0f, 1f, 0.172f, 1f, 0.572f, 0f, 0.4f, 0f }, ref group);
				AddClosedPolygon(new float[8] { 0.4f, 0f, 0.572f, 0f, 0.804f, 0.58f, 0.63199997f, 0.58f }, ref group);
				AddClosedPolygon(new float[8] { 0.688f, 0.72f, 0.86f, 0.72f, 1f, 1f, 0.828f, 1f }, ref group);
				return 1f;
			case 'Y':
				AddClosedPolygon(new float[8] { 0.808f, 0f, 0.98f, 0f, 0.39200002f, 1f, 0.22f, 1f }, ref group);
				AddClosedPolygon(new float[8] { 0f, 0f, 0.172f, 0f, 0.472f, 0.5f, 0.3f, 0.5f }, ref group);
				return 0.98f;
			case 'N':
				AddVerticalLine(0.7875f, ref group);
				AddClosedPolygon(new float[8] { 0f, 0f, 0.25f, 0f, 0.7875f, 0.68f, 0.7875f, 1f }, ref group);
				return 0.86f;
			case 'M':
				AddVerticalLine(1.0875f, ref group);
				group.Strokes.MoveTo(0.01461111f, -0.1f);
				group.Strokes.LineTo(0.6f, 0.72f);
				group.Strokes.LineTo(1.0875f, 0f);
				group.Strokes.LineTo(1.1552083f, -0.1f);
				return 1.16f;
			case 'W':
				AddClosedPolygon(new float[8] { 0f, 0f, 0.172f, 0f, 0.672f, 1f, 0.5f, 1f }, ref group);
				AddClosedPolygon(new float[8] { 0.54399997f, 0.3f, 0.716f, 0.3f, 1.066f, 1f, 0.894f, 1f }, ref group);
				AddClosedPolygon(new float[8] { 1.3939999f, 0f, 1.566f, 0f, 1.066f, 1f, 0.894f, 1f }, ref group);
				return 1.566f;
			default:
				return 0.5f;
		}
	}

	internal static void AddLineSegment(float x, float y, float toX, float toY, ref GlyphPathGroup group)
	{
		group.Strokes.MoveTo(x, y);
		group.Strokes.LineTo(toX, toY);
	}

	internal static void AddVerticalLine(float x, ref GlyphPathGroup group)
	{
		AddLineSegment(x, -0.1f, x, 1.1f, ref group);
	}

	internal static void AddArcSegment(float centerX, float centerY, float radius, float startDegrees, float sweepDegrees, bool connect, ref GlyphPathGroup group)
	{
		group.Strokes.ArcTo(new SKRect(centerX - radius, centerY - radius, centerX + radius, centerY + radius), startDegrees, sweepDegrees, !connect);
	}

	internal static void AddClosedPolygon(float[] coordinates, ref GlyphPathGroup group)
	{
		using var polygon = new SKPathBuilder();
		polygon.MoveTo(coordinates[0], coordinates[1]);
		for (int i = 2; i < coordinates.Length; i += 2)
		{
			polygon.LineTo(coordinates[i], coordinates[i + 1]);
		}
		polygon.Close();
		group.Polygons.Add(polygon.Detach());
	}

	internal static void AddHorizontalBandWithBottomLeftInset(float left, float right, float top, ref GlyphPathGroup group)
	{
		AddClosedPolygon(new float[8]
		{
			left,
			top,
			right,
			top,
			right,
			top + 0.145f,
			left + 0.17f,
			top + 0.145f
		}, ref group);
	}

	internal static void AddHorizontalBandWithTopLeftInset(float left, float right, float top, ref GlyphPathGroup group)
	{
		AddClosedPolygon(new float[8]
		{
			left + 0.17f,
			top,
			right,
			top,
			right,
			top + 0.145f,
			left,
			top + 0.145f
		}, ref group);
	}
}
