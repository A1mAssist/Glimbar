using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class IslandTextLayout
{
	private const int MaxEllipsizedTextCacheEntries = 512;
	private const int MaxWrappedTextCacheEntries = 64;
	private const int MaxPreviewTextCacheEntries = 256;
	private const int MaxSpacedTextLayoutCacheEntries = 128;

	private readonly Func<SKFont, string, float> _measureTextWidth;
	private readonly Dictionary<(string Text, SKFont Font, float Width), string> _ellipsizedTextCache = new();
	private readonly Dictionary<(string Text, SKFont Font, float Width, int MaxLines), string[]> _wrappedTextCache = new();
	private readonly Dictionary<(string Text, float Width, int Lines, SKFont Font), string[]> _previewTextCache = new();
	private readonly Dictionary<(string Text, SKFont Font), SpacedTextLayout> _spacedTextLayoutCache = new();
	private readonly LruCacheIndex<(string Text, SKFont Font, float Width)> _ellipsizedTextLru = new();
	private readonly LruCacheIndex<(string Text, SKFont Font, float Width, int MaxLines)> _wrappedTextLru = new();
	private readonly LruCacheIndex<(string Text, float Width, int Lines, SKFont Font)> _previewTextLru = new();
	private readonly LruCacheIndex<(string Text, SKFont Font)> _spacedTextLayoutLru = new();

	internal IslandTextLayout(Func<SKFont, string, float> measureTextWidth)
	{
		_measureTextWidth = measureTextWidth;
	}

	internal void ClearCaches()
	{
		_ellipsizedTextCache.Clear();
		_wrappedTextCache.Clear();
		_previewTextCache.Clear();
		_spacedTextLayoutCache.Clear();
	}

	internal string EllipsizeText(string text, SKFont font, float maxWidth)
	{
		if (string.IsNullOrEmpty(text)) return text;
		var key = (text, font, maxWidth);
		if (_ellipsizedTextCache.TryGetValue(key, out var cached))
		{
			_ellipsizedTextLru.Touch(key);
			return cached;
		}
		string result = EllipsizeTextCore(text, font, maxWidth);
		_ellipsizedTextLru.ResetIfStale(_ellipsizedTextCache.Count);
		_ellipsizedTextCache[key] = result;
		_ellipsizedTextLru.Add(key);
		while (_ellipsizedTextLru.EvictOldestIfOver(MaxEllipsizedTextCacheEntries, out var evictedKey))
		{
			_ellipsizedTextCache.Remove(evictedKey);
		}
		return result;
	}

	internal IReadOnlyList<string> WrapTextLines(string text, SKFont font, float maxWidth, int maxLines)
	{
		var key = (text, font, maxWidth, maxLines);
		if (_wrappedTextCache.TryGetValue(key, out var cached))
		{
			_wrappedTextLru.Touch(key);
			return cached;
		}
		string[] lines = WrapTextLinesCore(text, font, maxWidth, maxLines);
		_wrappedTextLru.ResetIfStale(_wrappedTextCache.Count);
		_wrappedTextCache[key] = lines;
		_wrappedTextLru.Add(key);
		while (_wrappedTextLru.EvictOldestIfOver(MaxWrappedTextCacheEntries, out var evictedKey))
		{
			_wrappedTextCache.Remove(evictedKey);
		}
		return lines;
	}

	internal string[] WrapPreviewText(string text, SKFont font, float width, int maxLines)
	{
		if (maxLines <= 0 || text.Length == 0) return [];
		var preview = PreviewPrefix(text, 600);
		var key = (preview, width, maxLines, font);
		if (_previewTextCache.TryGetValue(key, out var cached))
		{
			_previewTextLru.Touch(key);
			return cached;
		}

		var lines = new List<string>();
		foreach (var paragraph in preview.Replace("\r", "").Replace('\t', ' ').Split('\n'))
		{
			string line = "";
			foreach (string word in paragraph.Split(' '))
			{
				string candidate = line.Length == 0 ? word : line + " " + word;
				if (_measureTextWidth(font, candidate) <= width)
				{
					line = candidate;
					continue;
				}
				if (line.Length != 0) lines.Add(line);
				line = word;
				while (lines.Count <= maxLines && line.Length > 0 && _measureTextWidth(font, line) > width)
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
		string[] result = lines.ToArray();
		_previewTextLru.ResetIfStale(_previewTextCache.Count);
		_previewTextCache[key] = result;
		_previewTextLru.Add(key);
		while (_previewTextLru.EvictOldestIfOver(MaxPreviewTextCacheEntries, out var evictedKey))
		{
			_previewTextCache.Remove(evictedKey);
		}
		return result;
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

	internal float MeasureSpacedText(SKFont font, string text, float spacing)
	{
		SpacedTextLayout layout = GetOrCreateSpacedTextLayout(font, text);
		return layout.Width + spacing * Math.Max(0, layout.Elements.Length - 1);
	}

	internal void DrawCenteredSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing, SKPaint textPaint) =>
		DrawLeftAlignedSpacedText(canvas, text, x - MeasureSpacedText(font, text, spacing) / 2f, y, font, spacing, textPaint);

	internal void DrawLeftAlignedSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing, SKPaint textPaint)
	{
		SpacedTextLayout layout = GetOrCreateSpacedTextLayout(font, text);
		for (int index = 0; index < layout.Elements.Length; index++)
		{
			canvas.DrawText(layout.Elements[index], x, y, SKTextAlign.Left, font, textPaint);
			x += layout.Widths[index] + spacing;
		}
	}

	private string EllipsizeTextCore(string text, SKFont font, float width)
	{
		const int limit = 240;
		if (text.Length <= limit && _measureTextWidth(font, text) <= width) return text;
		float available = width - _measureTextWidth(font, "…");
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
			if (end <= limit && _measureTextWidth(font, text[..end]) <= width)
				low = middle;
			else
				high = middle - 1;
		}
		return low == starts.Length ? text.Length : starts[low];
	}

	private string[] WrapTextLinesCore(string text, SKFont font, float maxWidth, int maxLines)
	{
		var lines = new List<string>();
		string remaining = text.Trim();
		while (remaining.Length > 0 && lines.Count < maxLines)
		{
			if (lines.Count == maxLines - 1 || _measureTextWidth(font, remaining) <= maxWidth)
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

	private SpacedTextLayout GetOrCreateSpacedTextLayout(SKFont font, string text)
	{
		var key = (text, font);
		if (_spacedTextLayoutCache.TryGetValue(key, out var cached))
		{
			_spacedTextLayoutLru.Touch(key);
			return cached;
		}
		var elements = new List<string>();
		var widths = new List<float>();
		float width = 0f;
		TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text);
		while (enumerator.MoveNext())
		{
			string element = enumerator.GetTextElement();
			float elementWidth = font.MeasureText(element);
			elements.Add(element);
			widths.Add(elementWidth);
			width += elementWidth;
		}
		var layout = new SpacedTextLayout(elements.ToArray(), widths.ToArray(), width);
		_spacedTextLayoutLru.ResetIfStale(_spacedTextLayoutCache.Count);
		_spacedTextLayoutCache[key] = layout;
		_spacedTextLayoutLru.Add(key);
		while (_spacedTextLayoutLru.EvictOldestIfOver(MaxSpacedTextLayoutCacheEntries, out var evictedKey))
		{
			_spacedTextLayoutCache.Remove(evictedKey);
		}
		return layout;
	}

	private sealed class SpacedTextLayout(string[] elements, float[] widths, float width)
	{
		internal string[] Elements { get; } = elements;
		internal float[] Widths { get; } = widths;
		internal float Width { get; } = width;
	}
}
