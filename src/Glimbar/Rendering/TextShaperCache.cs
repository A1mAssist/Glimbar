using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Platform.Graphics;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Rendering;

internal sealed class TextShaperCache : IDisposable
{
	private readonly Dictionary<(int Codepoint, string Family, int Weight), SKTypeface?> _typefaceCache = new();

	private readonly Dictionary<(SKTypeface Face, float Size), SKFont> _fontCache = new();

	private readonly Dictionary<SKTypeface, SKShaper> _shaperCache = new();

	private readonly Dictionary<(string Text, SKTypeface Face, float Size), (SKTextBlob? Blob, float Width)> _textBlobCache = new();
	private readonly Dictionary<(string Text, SKTypeface Face, float Size, float Width), string> _ellipsizedText = new();

	private readonly LruCacheIndex<(int Codepoint, string Family, int Weight)> _typefaceLru = new();
	private readonly LruCacheIndex<(string Text, SKTypeface Face, float Size)> _textBlobLru = new();
	private readonly LruCacheIndex<(string Text, SKTypeface Face, float Size, float Width)> _ellipsizedTextLru = new();

	private const int _maxCachedBlobs = 512;
	private const int _maxCachedEllipsizedText = 128;
	private const int _maxCachedTypefaces = 2048;

	public float MeasureText(string text, SKFont font)
	{
		if (!string.IsNullOrEmpty(text))
		{
			return GetOrCreateTextBlob(text, font).Width;
		}
		return 0f;
	}

	public string Ellipsize(string text, SKFont font, float maxWidth)
	{
		if (MeasureText(text, font) <= maxWidth) return text;
		// Repeated title frames share the fitted string. The same font can be resized when DPI changes.
		var key = (text, font.Typeface, font.Size, maxWidth);
		if (_ellipsizedText.TryGetValue(key, out var fitted))
		{
			_ellipsizedTextLru.Touch(key);
			return fitted;
		}
		if (MeasureText("…", font) > maxWidth) return "";
		var starts = StringInfo.ParseCombiningCharacters(text);
		int low = 0, high = starts.Length - 1;
		while (low < high)
		{
			int count = (low + high + 1) / 2;
			if (MeasureText(text[..starts[count]].TrimEnd() + "…", font) <= maxWidth)
				low = count;
			else
				high = count - 1;
		}
		string result = text[..starts[low]].TrimEnd() + "…";
		_ellipsizedText[key] = result;
		_ellipsizedTextLru.Add(key);
		while (_ellipsizedTextLru.EvictOldestIfOver(_maxCachedEllipsizedText, out var evictedKey))
		{
			_ellipsizedText.Remove(evictedKey);
		}
		return result;
	}

	public void DrawText(SKCanvas canvas, string text, float x, float baseline, SKTextAlign alignment, SKFont font, SKPaint paint)
	{
		if (!string.IsNullOrEmpty(text))
		{
			var (blob, width) = GetOrCreateTextBlob(text, font);
			if (blob != null)
			{
				canvas.DrawText(blob, alignment switch
				{
					SKTextAlign.Center => x - width / 2f,
					SKTextAlign.Right => x - width,
					_ => x,
				}, baseline, paint);
			}
		}
	}

	public (SKPath? Path, float Width) ShapeTextPath(string text, SKFont font)
	{
		if (!string.IsNullOrEmpty(text))
		{
			return TextShaper.ShapeToPath(text, font, GetFallbackFont, GetShaper);
		}
		return (Path: null, Width: 0f);
	}

	private (SKTextBlob? Blob, float Width) GetOrCreateTextBlob(string text, SKFont font)
	{
		(string, SKTypeface, float) key = (text, font.Typeface, font.Size);
		if (_textBlobCache.TryGetValue(key, out var cached))
		{
			_textBlobLru.Touch(key);
			return cached;
		}
		var shapedText = ShapeTextBlob(text, font);
		_textBlobCache[key] = shapedText;
		_textBlobLru.Add(key);
		while (_textBlobLru.EvictOldestIfOver(_maxCachedBlobs, out var evictedKey))
		{
			if (_textBlobCache.Remove(evictedKey, out var evicted))
			{
				evicted.Blob?.Dispose();
			}
		}
		return shapedText;
	}

	private (SKTextBlob? Blob, float Width) ShapeTextBlob(string text, SKFont font)
	{
		return TextShaper.ShapeToBlob(text, font, GetFallbackFont, GetShaper);
	}

	private SKFont? GetFallbackFont(int codePoint, SKFont font)
	{
		string familyName = font.Typeface.FamilyName;
		int fontWeight = font.Typeface.FontWeight;
		var typefaceKey = (codePoint, familyName, fontWeight);
		if (!_typefaceCache.TryGetValue(typefaceKey, out SKTypeface? fallbackTypeface))
		{
			fallbackTypeface = FontCatalog.MatchFallbackTypeface(familyName, (SKFontStyleWeight)fontWeight, codePoint);
			_typefaceCache[typefaceKey] = fallbackTypeface;
			_typefaceLru.Add(typefaceKey);
			while (_typefaceLru.EvictOldestIfOver(_maxCachedTypefaces, out var evictedKey))
			{
				_typefaceCache.Remove(evictedKey);
			}
		}
		else
		{
			_typefaceLru.Touch(typefaceKey);
		}
		if (fallbackTypeface == null)
		{
			return null;
		}
		if (!_fontCache.TryGetValue((fallbackTypeface, font.Size), out SKFont? fallbackFont))
		{
			fallbackFont = new SKFont(fallbackTypeface, font.Size)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_fontCache[(fallbackTypeface, font.Size)] = fallbackFont;
		}
		return fallbackFont;
	}

	private SKShaper GetShaper(SKTypeface typeface)
	{
		if (!_shaperCache.TryGetValue(typeface, out SKShaper? shaper))
		{
			shaper = new SKShaper(typeface);
			_shaperCache[typeface] = shaper;
		}
		return shaper;
	}

	private void ReleaseCachedBlobs()
	{
		foreach (var entry in _textBlobCache.Values)
		{
			entry.Blob?.Dispose();
		}
		_textBlobCache.Clear();
		_textBlobLru.Clear();
	}

	public void Dispose()
	{
		ReleaseCachedBlobs();
		_ellipsizedText.Clear();
		_ellipsizedTextLru.Clear();
		foreach (SKShaper shaper in _shaperCache.Values)
		{
			shaper.Dispose();
		}
		_shaperCache.Clear();
		foreach (SKFont font in _fontCache.Values)
		{
			font.Dispose();
		}
		_fontCache.Clear();
		_typefaceCache.Clear();
		_typefaceLru.Clear();
	}
}
