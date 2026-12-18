using System;
using System.Collections.Generic;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Rendering;

internal sealed class IslandTextResources : IDisposable
{
	private const int MaxTextShapeCacheEntries = 1536;
	private const int MaxTextGlyphFitCacheEntries = 4096;
	private const int MaxTypefaceCacheEntries = 2048;

	private readonly LruCacheIndex<(string Text, SKFont Font)> _textShapeLru = new();
	private readonly LruCacheIndex<(string Text, SKTypeface Face)> _textGlyphFitLru = new();
	private readonly LruCacheIndex<(int Codepoint, string Family, int Weight)> _typefaceLru = new();

	private readonly Dictionary<(int Codepoint, string Family, int Weight), SKTypeface?> _typefaceCache = new();
	private readonly Dictionary<(string Family, int Weight, float Size), SKFont> _fontCache = new();
	private readonly Dictionary<SKTypeface, SKShaper> _shaperCache = new();
	private readonly Dictionary<(string Text, SKTypeface Face), bool> _textGlyphFitCache = new();
	private readonly Dictionary<(string Text, SKFont Font), IslandRenderer.TextShape> _textShapeCache = new();

	private SKFont _titleFont = null!;
	private SKFont _bodyFont = null!;
	private SKFont _captionFont = null!;
	private SKFont _largeTitleFont = null!;
	private SKFont _monoCaptionFont = null!;
	private SKFont _monoTitleFont = null!;
	private SKFont _monoBodyFont = null!;
	private SKShaper? _titleShaper;
	private bool _requiresShaping;

	public SKFont TitleFont => _titleFont;
	public SKFont BodyFont => _bodyFont;
	public SKFont CaptionFont => _captionFont;
	public SKFont LargeTitleFont => _largeTitleFont;
	public SKFont MonoCaptionFont => _monoCaptionFont;
	public SKFont MonoTitleFont => _monoTitleFont;
	public SKFont MonoBodyFont => _monoBodyFont;

	public void Reset()
	{
		_titleShaper?.Dispose();
		_titleShaper = null;
		ClearTextShapeCache();
		foreach (SKShaper shaper in _shaperCache.Values)
			shaper.Dispose();
		_shaperCache.Clear();
		foreach (SKFont font in _fontCache.Values)
			font.Dispose();
		_fontCache.Clear();
		_typefaceCache.Clear();
		_textGlyphFitCache.Clear();
		_typefaceLru.Clear();
		_textGlyphFitLru.Clear();
		if (_titleFont != null)
		{
			if (!ReferenceEquals(_monoCaptionFont, _captionFont))
				_monoCaptionFont.Dispose();
			if (!ReferenceEquals(_monoTitleFont, _largeTitleFont))
				_monoTitleFont.Dispose();
			if (!ReferenceEquals(_monoBodyFont, _bodyFont))
				_monoBodyFont.Dispose();
			_titleFont.Dispose();
			_bodyFont.Dispose();
			_captionFont.Dispose();
			_largeTitleFont.Dispose();
		}
	}

	public void Load(IslandMetrics metrics)
	{
		_titleFont = CreateFont(SKFontStyleWeight.SemiBold, metrics.TitleSize);
		_bodyFont = CreateFont(SKFontStyleWeight.Normal, metrics.SubtitleSize);
		_captionFont = CreateFont(SKFontStyleWeight.Medium, metrics.ClockSize);
		_largeTitleFont = CreateFont(SKFontStyleWeight.SemiBold, 26f);
		_requiresShaping = GlimbarLocalization.CurrentLanguage.Shaped;
		if (_requiresShaping)
			_titleShaper = new SKShaper(_titleFont.Typeface);

		// Scripts that need shaping use the same typeface as the surrounding text.
		var mono = _requiresShaping ? null : FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium);
		_monoCaptionFont = CreateMonospacedFont(mono, _captionFont);
		_monoTitleFont = CreateMonospacedFont(mono, _largeTitleFont);
		_monoBodyFont = CreateMonospacedFont(mono, _bodyFont);
	}

	public IslandRenderer.TextShape GetOrCreateTextShape(string text, SKFont font)
	{
		var key = (text, font);
		if (_textShapeCache.TryGetValue(key, out var cached))
		{
			_textShapeLru.Touch(key);
			return cached;
		}
		IslandRenderer.TextShape shape = ShapeText(text, font);
		_textShapeLru.ResetIfStale(_textShapeCache.Count);
		_textShapeCache[key] = shape;
		_textShapeLru.Add(key);
		while (_textShapeLru.EvictOldestIfOver(MaxTextShapeCacheEntries, out var evictedKey))
		{
			if (_textShapeCache.Remove(evictedKey, out var evictedShape))
				evictedShape.Blob?.Dispose();
		}
		return shape;
	}

	public bool CanRenderWithTypeface(string text, SKFont font)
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
			_textGlyphFitCache.Remove(evictedKey);
		return canRender;
	}

	public float MeasureTextWidth(SKFont font, string text)
	{
		if (string.IsNullOrEmpty(text))
			return 0f;
		return GetOrCreateTextShape(text, font).Width;
	}

	public void DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, SKPaint paint)
	{
		if (string.IsNullOrEmpty(text))
			return;
		IslandRenderer.TextShape shape = GetOrCreateTextShape(text, font);
		if (shape.Blob == null)
			return;
		canvas.DrawText(shape.Blob, GetAlignedTextLeft(x, shape.Width, alignment), y, paint);
	}

	internal static float GetAlignedTextLeft(float x, float width, SKTextAlign alignment) => alignment switch
	{
		SKTextAlign.Center => x - width / 2f,
		SKTextAlign.Right => x - width,
		_ => x
	};

	public void Dispose() => Reset();

	private IslandRenderer.TextShape ShapeText(string text, SKFont font)
	{
		if (BidiTextSegmenter.ContainsRightToLeft(text) || !CanRenderWithTypeface(text, font))
		{
			var (blob, width) = TextShaper.ShapeToBlob(text, font, GetFallbackFont, GetOrCreateShaper);
			return new IslandRenderer.TextShape(blob, width);
		}
		if (!_requiresShaping || _titleShaper == null)
			return new IslandRenderer.TextShape(SKTextBlob.Create(text, font), font.MeasureText(text));
		SKShaper.Result result = _titleShaper.Shape(text, font);
		using SKTextBlobBuilder builder = new();
		AppendPositionedGlyphRun(builder, result, font, 0f);
		return new IslandRenderer.TextShape(builder.Build(), result.Width);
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
				_typefaceCache.Remove(evictedKey);
		}
		else
		{
			_typefaceLru.Touch(typefaceKey);
		}
		if (typeface == null)
			return null;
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

	private void ClearTextShapeCache()
	{
		foreach (IslandRenderer.TextShape shape in _textShapeCache.Values)
			shape.Blob?.Dispose();
		_textShapeCache.Clear();
		_textShapeLru.Clear();
	}

	private static void AppendPositionedGlyphRun(SKTextBlobBuilder builder, SKShaper.Result result, SKFont font, float offsetX)
	{
		if (result.Codepoints.Length == 0)
			return;
		SKPositionedRunBuffer run = builder.AllocatePositionedRun(font, result.Codepoints.Length);
		Span<ushort> glyphs = run.Glyphs;
		Span<SKPoint> positions = run.Positions;
		for (int index = 0; index < result.Codepoints.Length; index++)
		{
			glyphs[index] = (ushort)result.Codepoints[index];
			positions[index] = new SKPoint(offsetX + result.Points[index].X, result.Points[index].Y);
		}
	}

	private static SKFont CreateMonospacedFont(SKTypeface? face, SKFont fallback) =>
		face == null ? fallback : new SKFont(face, fallback.Size)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = SKFontHinting.None
		};

	private static SKFont CreateFont(SKFontStyleWeight weight, float size)
	{
		var face = FontCatalog.GetTypefaceForCurrentLanguage(weight) ?? FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal)
			?? SKTypeface.FromFamilyName(FindInstalledFontFamily("Segoe UI Variable Text", "Segoe UI"),
				weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
		return new SKFont(face, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = FontCatalog.GetHintingMode(face)
		};
	}

	private static string FindInstalledFontFamily(params string[] candidates)
	{
		using SKFontManager manager = SKFontManager.Default;
		foreach (string family in candidates)
		{
			using SKTypeface face = manager.MatchFamily(family);
			if (face != null && string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase))
				return family;
		}
		return candidates[^1];
	}
}
