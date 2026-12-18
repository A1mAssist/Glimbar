using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TourStageRenderer
{
	private SKTypeface BaseTypeface(SKFontStyleWeight weight)
	{
		if (_baseTypefaces.TryGetValue(weight, out SKTypeface? cached))
		{
			return cached;
		}
		SKTypeface typeface = FontCatalog.GetSelectedTypeface(weight)
			?? SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
			?? SKTypeface.Default;
		_baseTypefaces[weight] = typeface;
		return typeface;
	}

	private SKFont GetFont(SKTypeface typeface, float size)
	{
		var key = (typeface, size);
		if (_fonts.TryGetValue(key, out SKFont? cached))
		{
			return cached;
		}
		var font = new SKFont(typeface, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.Antialias,
			Hinting = FontCatalog.GetHintingMode(typeface)
		};
		_fonts[key] = font;
		return font;
	}

	private SKTypeface ResolveTypeface(SKFontStyleWeight weight, int codePoint)
	{
		SKTypeface baseTypeface = BaseTypeface(weight);
		if (GetFont(baseTypeface, 14f).ContainsGlyph(codePoint))
		{
			return baseTypeface;
		}
		var key = (weight, codePoint);
		if (_fallbackTypefaces.TryGetValue(key, out SKTypeface? cached))
		{
			return cached;
		}
		SKTypeface fallback = FontCatalog.MatchFallbackTypeface("Segoe UI", weight, codePoint)
			?? SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
			?? baseTypeface;
		_fallbackTypefaces[key] = fallback;
		return fallback;
	}

	private static int FirstCodePoint(string element) =>
		element.Length >= 2 && char.IsHighSurrogate(element[0]) && char.IsLowSurrogate(element[1])
			? char.ConvertToUtf32(element, 0)
			: element[0];

	private static bool IsWideCodePoint(int codePoint) => codePoint is
		>= 0x2E80 and <= 0x9FFF or
		>= 0xF900 and <= 0xFAFF or
		>= 0xFF00 and <= 0xFFEF or
		>= 0x20000 and <= 0x323AF;

	private float MeasureText(string text, float size, SKFontStyleWeight weight)
	{
		float width = 0f;
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string element = text.Substring(index, length);
			SKTypeface typeface = ResolveTypeface(weight, FirstCodePoint(element));
			width += GetFont(typeface, size).MeasureText(element);
			index += length;
		}
		return width;
	}

	private void DrawText(SKCanvas canvas, string text, float x, float baseline, float size, SKFontStyleWeight weight, SKColor color)
	{
		_textPaint.Color = color;
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string first = text.Substring(index, length);
			SKTypeface typeface = ResolveTypeface(weight, FirstCodePoint(first));
			StringBuilder run = new(first);
			int next = index + length;
			while (next < text.Length)
			{
				int nextLength = StringInfo.GetNextTextElementLength(text.AsSpan(next));
				string element = text.Substring(next, nextLength);
				SKTypeface nextTypeface = ResolveTypeface(weight, FirstCodePoint(element));
				if (!ReferenceEquals(typeface, nextTypeface))
				{
					break;
				}
				run.Append(element);
				next += nextLength;
			}
			string runText = run.ToString();
			SKFont font = GetFont(typeface, size);
			canvas.DrawText(runText, x, baseline, SKTextAlign.Left, font, _textPaint);
			x += font.MeasureText(runText);
			index = next;
		}
	}

	private float BaselineForTop(float top, float lineHeight, float size, SKFontStyleWeight weight)
	{
		SKFont font = GetFont(BaseTypeface(weight), size);
		float textHeight = font.Metrics.Descent - font.Metrics.Ascent;
		return top + (lineHeight - textHeight) / 2f - font.Metrics.Ascent;
	}

	private string[] WrapText(string text, float size, SKFontStyleWeight weight, float maxWidth)
	{
		var tokens = new List<string>();
		var word = new StringBuilder();
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string element = text.Substring(index, length);
			int codePoint = FirstCodePoint(element);
			bool whitespace = element.Length == 1 && char.IsWhiteSpace(element[0]);
			if (whitespace || IsWideCodePoint(codePoint))
			{
				if (word.Length > 0)
				{
					tokens.Add(word.ToString());
					word.Clear();
				}
				tokens.Add(element);
			}
			else
			{
				word.Append(element);
			}
			index += length;
		}
		if (word.Length > 0)
		{
			tokens.Add(word.ToString());
		}

		var lines = new List<string>();
		var line = new StringBuilder();
		foreach (string token in tokens)
		{
			bool whitespace = token.Length == 1 && char.IsWhiteSpace(token[0]);
			if (whitespace)
			{
				if (line.Length > 0 && MeasureText(line.ToString() + token, size, weight) <= maxWidth)
				{
					line.Append(token);
				}
				continue;
			}
			string candidate = line.ToString() + token;
			if (line.Length == 0 || MeasureText(candidate, size, weight) <= maxWidth)
			{
				line.Append(token);
				continue;
			}
			lines.Add(line.ToString().TrimEnd());
			line.Clear();
			if (MeasureText(token, size, weight) <= maxWidth)
			{
				line.Append(token);
				continue;
			}
			int tokenIndex = 0;
			while (tokenIndex < token.Length)
			{
				int elementLength = StringInfo.GetNextTextElementLength(token.AsSpan(tokenIndex));
				string element = token.Substring(tokenIndex, elementLength);
				if (line.Length > 0 && MeasureText(line.ToString() + element, size, weight) > maxWidth)
				{
					lines.Add(line.ToString().TrimEnd());
					line.Clear();
				}
				line.Append(element);
				tokenIndex += elementLength;
			}
		}
		if (line.Length > 0)
		{
			lines.Add(line.ToString().TrimEnd());
		}
		return lines.Count > 0 ? lines.ToArray() : [""];
	}
}
