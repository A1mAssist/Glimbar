using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class LyricsDrawerWidget
{
	private SKFont GetFont(SKTypeface typeface, float size)
	{
		(SKTypeface, float) key = (typeface, MathF.Round(size, 2));
		if (!_fontCache.TryGetValue(key, out SKFont? font))
		{
			if (_fontCache.Count > 32)
			{
				ClearFontCache();
			}
			font = (_fontCache[key] = new SKFont(typeface, key.Item2));
		}
		return font;
	}

	private void ClearFontCache()
	{
		foreach (SKFont font in _fontCache.Values)
		{
			font.Dispose();
		}
		_fontCache.Clear();
	}

	private LyricsDrawerFrame ComputeFrame()
	{
		float scale = (float)base.GetDpiScale();
		float width = base.DrawerWindow?.Width ?? 0;
		float height = base.DrawerWindow?.Height ?? 0;
		SKRect header = new SKRect(0f, 0f, width, _headerHeight * scale);
		SKRect art = SKRect.Create(_horizontalPadding * scale, 16f * scale, 44f * scale, 44f * scale);
		float closeSize = 26f * scale;
		SKRect close = SKRect.Create(width - _closeMargin * scale - closeSize, _closeMargin * scale, closeSize, closeSize);
		SKRect bar = new SKRect(_horizontalPadding * scale, height - _horizontalPadding * scale, width - _horizontalPadding * scale, height - 19f * scale);
		SKRect body = new SKRect(_horizontalPadding * scale, header.Bottom, width - _horizontalPadding * scale, bar.Top - 14f * scale);
		SKRect turnOn = SKRect.Create(width / 2f - 80f * scale, body.MidY + 46f * scale, 160f * scale, 34f * scale);
		return new LyricsDrawerFrame(new SKRect(0f, 0f, width, height), header, art, close, body, bar, turnOn, scale);
	}

	private List<LyricsLinePlacement> BuildLinePlacements(LyricSheet sheet, float width, float scale)
	{
		string fontFile = FontCatalog.SelectedFontFile;
		if (ReferenceEquals(sheet, _lastSheet) && Math.Abs(width - _layoutWidth) < 0.5f
			&& _layoutScale == scale && _layoutFont == fontFile)
		{
			return _linePlacements;
		}
		if ((object)sheet != _lastSheet)
		{
			_scrollTarget = 0f;
		}
		List<LyricsLinePlacement> placements = new List<LyricsLinePlacement>(sheet.Lines.Count);
		// The shared shaper chooses fallback glyphs per run, including inside mixed Chinese/Latin lines.
		var face = BoldTypeface;
		var font = GetFont(face, _lyricFontSize * scale);
		float top = 0f;
		for (int index = 0; index < sheet.Lines.Count; index++)
		{
			if (!sheet.Synced && sheet.Lines[index].Text.Length == 0)
			{
				placements.Add(new LyricsLinePlacement(index, Array.Empty<string>(), top, 14f * scale, face));
				top += 14f * scale;
				continue;
			}
			string text = ((sheet.Lines[index].Text.Length > 0) ? sheet.Lines[index].Text : "♪");
			string[] rows = WrapLines(text, font, width);
			float height = (float)rows.Length * _lineHeight * scale;
			placements.Add(new LyricsLinePlacement(index, rows, top, height, face));
			top += height + 14f * scale;
		}
		_linePlacements = placements;
		_lastSheet = sheet;
		_layoutWidth = width;
		_layoutScale = scale;
		_layoutFont = fontFile;
		return placements;
	}

	private string[] WrapLines(string text, SKFont font, float maxWidth)
	{
		text = text.Trim();
		if (_textShaper.MeasureText(text, font) <= maxWidth) return [text];
		var lines = new List<string>();
		int start = 0;
		while (start < text.Length)
		{
			// Grow a bounded slice for unspaced lyrics. A single grapheme always makes progress.
			int end = start + StringInfo.GetNextTextElementLength(text.AsSpan(start));
			int boundary = -1;
			while (end < text.Length)
			{
				if (char.IsWhiteSpace(text[end])) boundary = end;
				int next = end + StringInfo.GetNextTextElementLength(text.AsSpan(end));
				if (_textShaper.MeasureText(text[start..next], font) > maxWidth) break;
				end = next;
			}
			if (end < text.Length && boundary > start) end = boundary;
			end = TextLineBreak.BeforePunctuation(text, start, end);
			lines.Add(text[start..end].TrimEnd());
			start = end;
			while (start < text.Length && char.IsWhiteSpace(text[start]))
				start += StringInfo.GetNextTextElementLength(text.AsSpan(start));
		}
		return lines.ToArray();
	}
}
