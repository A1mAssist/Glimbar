using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private string EllipsizeText(string text, SKFont font, float maxWidth)
	{
		if (string.IsNullOrEmpty(text)) return text;
		var key = (text, font, maxWidth);
		if (_ellipsizedTextCache.TryGetValue(key, out var cached)) return cached;
		string result = EllipsizeTextCore(text, font, maxWidth);
		if (_ellipsizedTextCache.Count >= 512) _ellipsizedTextCache.Clear();
		return _ellipsizedTextCache[key] = result;
	}

	private string EllipsizeTextCore(string text, SKFont font, float width)
	{
		const int limit = 240;
		if (text.Length <= limit && MeasureTextWidth(font, text) <= width) return text;
		float available = width - MeasureTextWidth(font, "…");
		if (available < 0) return "";
		int length = FitPrefix(text, font, available, limit);
		return text[..length].TrimEnd() + "…";
	}

	// Keep boundaries on complete text elements, including emoji and combining marks.
	private int FitPrefix(string text, SKFont font, float width, int limit)
	{
		var starts = StringInfo.ParseCombiningCharacters(text);
		int low = 0, high = Math.Min(limit, starts.Length);
		while (low < high)
		{
			int middle = (low + high + 1) / 2;
			int end = middle == starts.Length ? text.Length : starts[middle];
			if (end <= limit && MeasureTextWidth(font, text[..end]) <= width)
				low = middle;
			else
				high = middle - 1;
		}
		return low == starts.Length ? text.Length : starts[low];
	}

	private IReadOnlyList<string> WrapTextLines(string text, SKFont font, float maxWidth, int maxLines)
	{
		var key = (text, font, maxWidth, maxLines);
		if (_wrappedTextCache.TryGetValue(key, out var cached))
		{
			return cached;
		}
		string[] lines = WrapTextLinesCore(text, font, maxWidth, maxLines);
		if (_wrappedTextCache.Count >= 64)
		{
			_wrappedTextCache.Clear();
		}
		_wrappedTextCache[key] = lines;
		return lines;
	}

	internal string[] WrapTextLinesCore(string text, SKFont font, float maxWidth, int maxLines)
	{
		var lines = new List<string>();
		string remaining = text.Trim();
		while (remaining.Length > 0 && lines.Count < maxLines)
		{
			if (lines.Count == maxLines - 1 || MeasureTextWidth(font, remaining) <= maxWidth)
			{
				lines.Add(EllipsizeText(remaining, font, maxWidth));
				break;
			}
			int end = FitPrefix(remaining, font, maxWidth, remaining.Length);
			if (end == 0) end = StringInfo.GetNextTextElementLength(remaining);
			int space = remaining.LastIndexOf(' ', Math.Min(end, remaining.Length - 1));
			if (space > end / 2) end = space;
			end = TextLineBreak.BeforePunctuation(remaining, 0, end);
			lines.Add(remaining[..end].TrimEnd());
			remaining = remaining[end..].TrimStart();
		}
		return lines.ToArray();
	}

	internal string[] WrapPreviewText(string text, SKFont font, float width, int maxLines)
	{
		if (maxLines <= 0 || text.Length == 0) return [];
		var preview = PreviewPrefix(text, 600);
		var key = (preview, width, maxLines, font);
		if (_previewTextCache.TryGetValue(key, out var cached)) return cached;

		var lines = new List<string>();
		foreach (var paragraph in preview.Replace("\r", "").Replace('\t', ' ').Split('\n'))
		{
			string line = "";
			foreach (string word in paragraph.Split(' '))
			{
				string candidate = line.Length == 0 ? word : line + " " + word;
				if (MeasureTextWidth(font, candidate) <= width)
				{
					line = candidate;
					continue;
				}
				if (line.Length != 0) lines.Add(line);
				line = word;
				while (lines.Count <= maxLines && line.Length > 0 && MeasureTextWidth(font, line) > width)
				{
					int count = FitPrefix(line, font, width, line.Length);
					if (count == 0) count = StringInfo.GetNextTextElementLength(line);
					if (count == line.Length) break;
					// Prefer a path component boundary, but never split a joined text element.
					int separator = line.AsSpan(0, count).LastIndexOfAny("/\\-_.");
					if (separator >= count / 2 && StringInfo.GetNextTextElementLength(line.AsSpan(separator)) == 1)
						count = separator + 1;
					count = TextLineBreak.BeforePunctuation(line, 0, count);
					lines.Add(line[..count]);
					line = line[count..];
				}
				if (lines.Count > maxLines) break;
			}
			lines.Add(line);
			if (lines.Count > maxLines) break;
		}
		while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
		if (lines.Count > maxLines)
		{
			lines.RemoveRange(maxLines, lines.Count - maxLines);
			lines[^1] = EllipsizeText(lines[^1] + " …", font, width);
		}
		if (_previewTextCache.Count >= 256) _previewTextCache.Clear();
		return _previewTextCache[key] = lines.ToArray();
	}

	internal static string PreviewPrefix(string text, int limit)
	{
		if (text.Length <= limit) return text;
		int end = 0;
		while (end < limit)
		{
			int next = end + StringInfo.GetNextTextElementLength(text.AsSpan(end));
			if (next > limit) break;
			end = next;
		}
		return text[..end];
	}

	private void DrawCenteredSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing) =>
		DrawLeftAlignedSpacedText(canvas, text, x - MeasureSpacedText(font, text, spacing) / 2f, y, font, spacing);

	private static float MeasureSpacedText(SKFont font, string text, float spacing)
	{
		float width = 0;
		int count = 0;
		foreach (string element in EnumerateTextElements(text))
		{
			width += font.MeasureText(element);
			count++;
		}
		return width + spacing * Math.Max(0, count - 1);
	}

	private static IEnumerable<string> EnumerateTextElements(string text)
	{
		var elements = StringInfo.GetTextElementEnumerator(text);
		while (elements.MoveNext()) yield return elements.GetTextElement();
	}

	private void DrawLeftAlignedSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing)
	{
		foreach (string element in EnumerateTextElements(text))
		{
			canvas.DrawText(element, x, y, SKTextAlign.Left, font, _textPaint);
			x += font.MeasureText(element) + spacing;
		}
	}
}
