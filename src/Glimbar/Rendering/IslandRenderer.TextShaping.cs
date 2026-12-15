using System;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private bool CanRenderWithTypeface(string text, SKFont font)
	{
		var key = (text, font.Typeface);
		if (_textGlyphFitCache.TryGetValue(key, out var canRender))
		{
			return canRender;
		}
		canRender = true;
		foreach (Rune rune in text.EnumerateRunes())
		{
			if (rune.Value > 127 && !font.ContainsGlyph(rune.Value) && !TextShaper.ShouldUsePreviousFont(rune))
			{
				canRender = false;
				break;
			}
		}
		if (_textGlyphFitCache.Count > 2000)
		{
			_textGlyphFitCache.Clear();
		}
		_textGlyphFitCache[key] = canRender;
		return canRender;
	}

	private SKFont? GetFallbackFont(int codePoint, SKFont font)
	{
		string familyName = font.Typeface.FamilyName;
		int fontWeight = font.Typeface.FontWeight;
		var typefaceKey = (codePoint, familyName, fontWeight);
		if (!_typefaceCache.TryGetValue(typefaceKey, out SKTypeface? typeface))
		{
			typeface = FontCatalog.MatchFallbackTypeface(familyName, (SKFontStyleWeight)fontWeight, codePoint);
			if (_typefaceCache.Count > 2000)
			{
				_typefaceCache.Clear();
			}
			_typefaceCache[typefaceKey] = typeface;
		}
		if (typeface == null)
		{
			return null;
		}
		(string, int, float) key = (typeface.FamilyName, typeface.FontWeight, font.Size);
		if (!_fontCache.TryGetValue(key, out SKFont? fallback))
		{
			fallback = new SKFont(typeface, font.Size)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_fontCache[key] = fallback;
		}
		return fallback;
	}

	private SKShaper GetOrCreateShaper(SKTypeface typeface)
	{
		if (!_shaperCache.TryGetValue(typeface, out SKShaper? shaper))
		{
			shaper = new SKShaper(typeface);
			_shaperCache[typeface] = shaper;
		}
		return shaper;
	}

	private static void AppendPositionedGlyphRun(SKTextBlobBuilder builder, SKShaper.Result result, SKFont font, float offsetX)
	{
		if (result.Codepoints.Length == 0) return;

		SKPositionedRunBuffer run = builder.AllocatePositionedRun(font, result.Codepoints.Length);
		Span<ushort> glyphs = run.Glyphs;
		Span<SKPoint> positions = run.Positions;
		for (int index = 0; index < result.Codepoints.Length; index++)
		{
			glyphs[index] = (ushort)result.Codepoints[index];
			positions[index] = new SKPoint(offsetX + result.Points[index].X, result.Points[index].Y);
		}
	}

	private TextShape GetOrCreateTextShape(string text, SKFont font)
	{
		var key = (text, font);
		if (_textShapeCache.TryGetValue(key, out var cached))
		{
			return cached;
		}
		TextShape shape = ShapeText(text, font);
		if (_textShapeCache.Count >= 768)
		{
			ClearTextShapeCache();
		}
		_textShapeCache[key] = shape;
		return shape;
	}

	private TextShape ShapeText(string text, SKFont font)
	{
		if (BidiTextSegmenter.ContainsRightToLeft(text) || !CanRenderWithTypeface(text, font))
		{
			var (blob, width) = TextShaper.ShapeToBlob(text, font, GetFallbackFont, GetOrCreateShaper);
			return new TextShape(blob, width);
		}
		if (!_requiresShaping || _titleShaper == null)
		{
			return new TextShape(SKTextBlob.Create(text, font), font.MeasureText(text));
		}
		SKShaper.Result result = _titleShaper.Shape(text, font);
		using SKTextBlobBuilder builder = new SKTextBlobBuilder();
		AppendPositionedGlyphRun(builder, result, font, 0f);
		return new TextShape(builder.Build(), result.Width);
	}

	private void ClearTextShapeCache()
	{
		foreach (TextShape shape in _textShapeCache.Values)
		{
			shape.Blob?.Dispose();
		}
		_textShapeCache.Clear();
	}

	private void DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, SKPaint paint)
	{
		if (string.IsNullOrEmpty(text)) return;
		TextShape shape = GetOrCreateTextShape(text, font);
		if (shape.Blob == null) return;
		canvas.DrawText(shape.Blob, GetAlignedTextLeft(x, shape.Width, alignment), y, paint);
	}

	private static float GetAlignedTextLeft(float x, float width, SKTextAlign alignment) => alignment switch
	{
		SKTextAlign.Center => x - width / 2f,
		SKTextAlign.Right => x - width,
		_ => x
	};

	private float MeasureTextWidth(SKFont font, string text)
	{
		if (string.IsNullOrEmpty(text)) return 0f;
		if (_textShapeCache.TryGetValue((text, font), out var shape)) return shape.Width;
		if (BidiTextSegmenter.ContainsRightToLeft(text) || !CanRenderWithTypeface(text, font))
			return TextShaper.MeasureWidth(text, font, GetFallbackFont, GetOrCreateShaper);
		return _requiresShaping && _titleShaper != null ? _titleShaper.Shape(text, font).Width : font.MeasureText(text);
	}
}
