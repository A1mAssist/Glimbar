using System;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private const int MaxTextShapeCacheEntries = 1536;
	private const int MaxTextGlyphFitCacheEntries = 4096;
	private const int MaxTypefaceCacheEntries = 2048;

	private readonly LruCacheIndex<(string Text, SKFont Font)> _textShapeLru = new();
	private readonly LruCacheIndex<(string Text, SKTypeface Face)> _textGlyphFitLru = new();
	private readonly LruCacheIndex<(int Codepoint, string Family, int Weight)> _typefaceLru = new();

	private bool CanRenderWithTypeface(string text, SKFont font)
	{
		var key = (text, font.Typeface);
		if (_textGlyphFitCache.TryGetValue(key, out var canRender))
		{
			_textGlyphFitLru.Touch(key);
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
		_textGlyphFitLru.ResetIfStale(_textGlyphFitCache.Count);
		_textGlyphFitCache[key] = canRender;
		_textGlyphFitLru.Add(key);
		while (_textGlyphFitLru.EvictOldestIfOver(MaxTextGlyphFitCacheEntries, out var evictedKey))
		{
			_textGlyphFitCache.Remove(evictedKey);
		}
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
			_typefaceLru.ResetIfStale(_typefaceCache.Count);
			_typefaceCache[typefaceKey] = typeface;
			_typefaceLru.Add(typefaceKey);
			while (_typefaceLru.EvictOldestIfOver(MaxTypefaceCacheEntries, out var evictedKey))
			{
				_typefaceCache.Remove(evictedKey);
			}
		}
		else
		{
			_typefaceLru.Touch(typefaceKey);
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
			_textShapeLru.Touch(key);
			return cached;
		}
		TextShape shape = ShapeText(text, font);
		_textShapeLru.ResetIfStale(_textShapeCache.Count);
		_textShapeCache[key] = shape;
		_textShapeLru.Add(key);
		while (_textShapeLru.EvictOldestIfOver(MaxTextShapeCacheEntries, out var evictedKey))
		{
			if (_textShapeCache.Remove(evictedKey, out var evictedShape))
			{
				evictedShape.Blob?.Dispose();
			}
		}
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
		_textShapeLru.Clear();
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
		return GetOrCreateTextShape(text, font).Width;
	}
}
