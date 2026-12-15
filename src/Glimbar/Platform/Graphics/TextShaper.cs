using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HarfBuzzSharp;
using Glimbar.Core.Common;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Platform.Graphics;

internal static class TextShaper
{
	public static (SKTextBlob? Blob, float Width) ShapeToBlob(string text, SKFont baseFont, Func<int, SKFont, SKFont?> fallback, Func<SKTypeface, SKShaper> getShaper)
	{
		using SKTextBlobBuilder builder = new SKTextBlobBuilder();
		float width = 0f;
		foreach (var (runText, font, rightToLeft) in EnumerateVisualRuns(text, baseFont, fallback))
		{
			SKShaper.Result result = ShapeRun(getShaper(font.Typeface), runText, font, rightToLeft);
			if (result.Codepoints.Length != 0)
			{
				SKPositionedRunBuffer buffer = builder.AllocatePositionedRun(font, result.Codepoints.Length);
				Span<ushort> glyphs = buffer.Glyphs;
				Span<SKPoint> positions = buffer.Positions;
				for (int index = 0; index < result.Codepoints.Length; index++)
				{
					glyphs[index] = (ushort)result.Codepoints[index];
					positions[index] = new SKPoint(width + result.Points[index].X, result.Points[index].Y);
				}
				width += result.Width;
			}
		}
		return (Blob: builder.Build(), Width: width);
	}

	public static (SKPath? Path, float Width) ShapeToPath(string text, SKFont baseFont, Func<int, SKFont, SKFont?> fallback, Func<SKTypeface, SKShaper> getShaper)
	{
		using var path = new SKPathBuilder();
		float width = 0;
		foreach (var (runText, font, rightToLeft) in EnumerateVisualRuns(text, baseFont, fallback))
		{
			var run = ShapeRun(getShaper(font.Typeface), runText, font, rightToLeft);
			for (int index = 0; index < run.Codepoints.Length; index++)
			{
				using var glyph = font.GetGlyphPath((ushort)run.Codepoints[index]);
				if (glyph is null || glyph.IsEmpty) continue;
				path.AddPath(glyph, width + run.Points[index].X, run.Points[index].Y);
			}
			width += run.Width;
		}
		var outline = path.Detach();
		if (!outline.IsEmpty) return (outline, width);
		outline.Dispose();
		return (null, width);
	}

	public static float MeasureWidth(string text, SKFont baseFont, Func<int, SKFont, SKFont?> fallback, Func<SKTypeface, SKShaper> getShaper)
	{
		return EnumerateVisualRuns(text, baseFont, fallback).Sum(((string Text, SKFont Font, bool RightToLeft) run) => ShapeRun(getShaper(run.Font.Typeface), run.Text, run.Font, run.RightToLeft).Width);
	}

	private static IEnumerable<(string Text, SKFont Font, bool RightToLeft)> EnumerateVisualRuns(string text, SKFont baseFont, Func<int, SKFont, SKFont?> fallback)
	{
		foreach (BidiRun bidiRun in BidiTextSegmenter.GetRuns(text))
		{
			List<(string, SKFont)> fontRuns = SplitIntoFontRuns(text.Substring(bidiRun.Start, bidiRun.Length), baseFont, fallback);
			if (bidiRun.RightToLeft)
			{
				fontRuns.Reverse();
			}
			foreach (var (runText, runFont) in fontRuns)
			{
				yield return (Text: runText, Font: runFont, RightToLeft: bidiRun.RightToLeft);
			}
		}
	}

	public static List<(string Text, SKFont Font)> SplitIntoFontRuns(string text, SKFont baseFont, Func<int, SKFont, SKFont?> fallback)
	{
		var runs = new List<(string, SKFont)>();
		var runText = new StringBuilder();
		SKFont? current = null;
		foreach (Rune rune in text.EnumerateRunes())
		{
			SKFont? font = current is not null && ShouldUsePreviousFont(rune) ? current
				: rune.IsAscii || baseFont.ContainsGlyph(rune.Value) ? baseFont
				: fallback(rune.Value, baseFont);
			if (font is null) continue;
			if (current is not null && font != current)
			{
				runs.Add((runText.ToString(), current));
				runText.Clear();
			}
			current = font;
			runText.Append(rune.ToString());
		}
		if (current is not null && runText.Length > 0) runs.Add((runText.ToString(), current));
		return runs;
	}

	// Keep joiners, emoji modifiers, tags and combining marks with their base glyph.
	public static bool ShouldUsePreviousFont(Rune rune) =>
		rune.Value is 0x200D or 0x20E3 or 0xFE0E or 0xFE0F
			or (>= 0x1F3FB and <= 0x1F3FF) or (>= 0xE0020 and <= 0xE007F)
		|| Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
			or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

	private static SKShaper.Result ShapeRun(SKShaper shaper, string text, SKFont font, bool isRightToLeft)
	{
		using HarfBuzzSharp.Buffer buffer = new HarfBuzzSharp.Buffer();
		buffer.AddUtf16(text);
		buffer.GuessSegmentProperties();
		buffer.Direction = (isRightToLeft ? Direction.RightToLeft : Direction.LeftToRight);
		return shaper.Shape(buffer, font);
	}
}
