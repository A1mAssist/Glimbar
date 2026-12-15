using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Glimbar.Rendering;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Services.Integrations;

internal sealed class TextLayoutEngine : IDisposable
{
	private readonly SKTypeface _regularTypeface;

	private readonly SKTypeface _boldTypeface;

	private readonly Dictionary<(int Codepoint, bool Bold), SKTypeface?> _fallbackTypefaces = new();

	private readonly Dictionary<SKTypeface, SKShaper> _shapers = new Dictionary<SKTypeface, SKShaper>();

	private readonly Dictionary<SKTypeface, SKFont> _fonts = new Dictionary<SKTypeface, SKFont>();

	private readonly List<SKTypeface> _ownedTypefaces = new List<SKTypeface>();

	private readonly Dictionary<(string Word, bool Bold), List<ShapedTextRun>> _wordCache = new Dictionary<(string, bool), List<ShapedTextRun>>();

	private const int WordCacheCapacity = 5000;

	private const string FallbackFamily = "Segoe UI";

	public float FontSize { get; }
	private readonly string _fontFile = FontCatalog.SelectedFontFile;
	public bool UsesCurrentFont => _fontFile == FontCatalog.SelectedFontFile;

	public float Ascent { get; }

	public float GetLineHeight()
	{
		return FontSize * 1.36f;
	}

	public TextLayoutEngine(float fontSize)
	{
		FontSize = fontSize;
		_regularTypeface = FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal) ?? CreateDefaultTypeface(SKFontStyleWeight.Normal) ?? SKTypeface.Default;
		_boldTypeface = FontCatalog.GetSelectedTypeface(SKFontStyleWeight.SemiBold) ?? CreateDefaultTypeface(SKFontStyleWeight.SemiBold) ?? _regularTypeface;
		Ascent = 0f - GetFont(_regularTypeface).Metrics.Ascent;
	}

	private SKTypeface? CreateDefaultTypeface(SKFontStyleWeight weight)
	{
		SKTypeface typeface = SKTypeface.FromFamilyName(FallbackFamily, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
		if (typeface == null)
		{
			return null;
		}
		return TrackTypeface(typeface);
	}

	private SKTypeface TrackTypeface(SKTypeface typeface)
	{
		if (!_ownedTypefaces.Contains(typeface))
		{
			_ownedTypefaces.Add(typeface);
		}
		return typeface;
	}

	private SKFont GetFont(SKTypeface typeface)
	{
		if (_fonts.TryGetValue(typeface, out SKFont? font))
		{
			return font;
		}
		font = new SKFont(typeface, FontSize)
		{
			Subpixel = true,
			Edging = SKFontEdging.Antialias,
			Hinting = FontCatalog.GetHintingMode(typeface)
		};
		_fonts[typeface] = font;
		return font;
	}

	private SKTypeface? ResolveTypeface(int codepoint, bool bold)
	{
		SKTypeface primary = bold ? _boldTypeface : _regularTypeface;
		if (GetFont(primary).ContainsGlyph(codepoint))
		{
			return primary;
		}
		if (_fallbackTypefaces.TryGetValue((codepoint, bold), out SKTypeface? cached))
		{
			return cached;
		}

		// A system match may also be in use by the island or taskbar shaper.
		var fallback = FontCatalog.MatchFallbackTypeface(FallbackFamily,
			bold ? SKFontStyleWeight.SemiBold : SKFontStyleWeight.Normal, codepoint);
		_fallbackTypefaces[(codepoint, bold)] = fallback;
		return fallback;
	}

	private static bool ContinuesCluster(Rune current, Rune previous)
	{
		const int zeroWidthJoiner = 0x200D;
		return previous.Value == zeroWidthJoiner
			|| current.Value is zeroWidthJoiner or 0x20E3 or 0xFE0E or 0xFE0F
			|| current.Value is >= 0x1F3FB and <= 0x1F3FF
			|| current.Value is >= 0xE0020 and <= 0xE007F
			|| Rune.GetUnicodeCategory(current) is UnicodeCategory.NonSpacingMark
				or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
	}

	private List<ShapedTextRun> ShapeWord(string word, bool bold)
	{
		if (_wordCache.TryGetValue((word, bold), out List<ShapedTextRun>? runs))
		{
			return runs;
		}
		if (_wordCache.Count >= WordCacheCapacity)
		{
			_wordCache.Clear();
		}
		runs = ShapeRuns(word, bold);
		_wordCache[(word, bold)] = runs;
		return runs;
	}

	private List<ShapedTextRun> ShapeRuns(string text, bool bold)
	{
		List<ShapedTextRun> runs = new List<ShapedTextRun>();
		if (text.Length == 0)
		{
			return runs;
		}
		StringBuilder runText = new StringBuilder();
		SKTypeface? currentTypeface = null;
		Rune previous = default;
		foreach (Rune rune in text.EnumerateRunes())
		{
			SKTypeface? typeface = currentTypeface is not null && ContinuesCluster(rune, previous) ? currentTypeface : ResolveTypeface(rune.Value, bold);
			if (typeface != null)
			{
				if (currentTypeface != null && typeface != currentTypeface)
				{
					runs.Add(ShapeRun(runText.ToString(), currentTypeface));
					runText.Clear();
				}
				currentTypeface = typeface;
				runText.Append(rune.ToString());
				previous = rune;
			}
		}
		if (currentTypeface != null && runText.Length > 0)
		{
			runs.Add(ShapeRun(runText.ToString(), currentTypeface));
		}
		return runs;
	}

	private ShapedTextRun ShapeRun(string text, SKTypeface typeface)
	{
		if (!_shapers.TryGetValue(typeface, out SKShaper? shaper))
		{
			shaper = new SKShaper(typeface);
			_shapers[typeface] = shaper;
		}
		SKFont font = GetFont(typeface);
		SKShaper.Result result = shaper.Shape(text, font);
		ushort[] glyphs = new ushort[result.Codepoints.Length];
		for (int index = 0; index < glyphs.Length; index++)
		{
			glyphs[index] = (ushort)result.Codepoints[index];
		}
		return new ShapedTextRun(font, glyphs, result.Points, result.Width);
	}

	public float MeasureSpaceWidth(bool bold)
	{
		return GetFont(bold ? _boldTypeface : _regularTypeface).MeasureText(" ");
	}

	public (List<PlacedRun> Runs, int Lines) LayoutWords(
		IEnumerable<(string Text, bool Bold, SKColor Color)> words, float x, float maxWidth)
	{
		List<PlacedRun> placed = new List<PlacedRun>();
		int line = 0;
		foreach (var (text, bold, color) in words)
		{
			if (text.Length == 0)
			{
				continue;
			}
			List<ShapedTextRun> runs = ShapeWord(text, bold);
			float wordWidth = runs.Sum((ShapedTextRun run) => run.Width);
			float spaceWidth = MeasureSpaceWidth(bold);
			if (x > 0f && x + wordWidth > maxWidth)
			{
				line++;
				x = 0f;
			}
			if (wordWidth > maxWidth)
			{
				foreach (var part in WrapLongWord(text, bold, maxWidth - x, maxWidth))
				{
					if (part.NewLine)
					{
						line++;
						x = 0f;
					}
					foreach (ShapedTextRun run in part.Runs)
					{
						placed.Add(new PlacedRun(run, x, line, color));
						x += run.Width;
					}
				}
				x += spaceWidth;
				continue;
			}
			foreach (ShapedTextRun run in runs)
			{
				placed.Add(new PlacedRun(run, x, line, color));
				x += run.Width;
			}
			x += spaceWidth;
		}
		return (Runs: placed, Lines: line + 1);
	}

	private IEnumerable<(bool NewLine, List<ShapedTextRun> Runs)> WrapLongWord(string word, bool bold, float remainingWidth, float lineWidth)
	{
		float availableWidth = Math.Max(remainingWidth, FontSize);
		int start = 0;
		while (start < word.Length)
		{
			// Advance by at least one complete text element, even on a very narrow line.
			int end = start + StringInfo.GetNextTextElementLength(word.AsSpan(start));
			var runs = ShapeRuns(word[start..end], bold);
			while (end < word.Length)
			{
				int next = end + StringInfo.GetNextTextElementLength(word.AsSpan(end));
				var candidate = ShapeRuns(word[start..next], bold);
				if (candidate.Sum(run => run.Width) > availableWidth) break;
				runs = candidate;
				end = next;
			}
			int adjusted = TextLineBreak.BeforePunctuation(word, start, end);
			if (adjusted != end)
			{
				end = adjusted;
				runs = ShapeRuns(word[start..end], bold);
			}
			yield return (NewLine: start != 0, Runs: runs);
			start = end;
			availableWidth = lineWidth;
		}
	}

	public List<ShapedTextRun> ShapeEllipsizedText(string text, bool bold, float maxWidth)
	{
		List<ShapedTextRun> runs = ShapeRuns(text, bold);
		if (runs.Sum((ShapedTextRun run) => run.Width) <= maxWidth)
		{
			return runs;
		}
		var fitted = ShapeRuns("…", bold);
		if (fitted.Sum(run => run.Width) > maxWidth) return [];
		var starts = StringInfo.ParseCombiningCharacters(text);
		int low = 0;
		int high = starts.Length - 1;
		while (low < high)
		{
			int prefixLength = (low + high + 1) / 2;
			var candidate = ShapeRuns(text[..starts[prefixLength]].TrimEnd() + "…", bold);
			if (candidate.Sum(run => run.Width) <= maxWidth)
			{
				fitted = candidate;
				low = prefixLength;
			}
			else
			{
				high = prefixLength - 1;
			}
		}
		return fitted;
	}

	public void DrawRun(SKCanvas canvas, ShapedTextRun run, float x, float baseline, SKPaint paint)
	{
		if (run.Glyphs.Length == 0)
		{
			return;
		}
		using SKTextBlobBuilder builder = new SKTextBlobBuilder();
		SKPositionedRunBuffer positionedRun = builder.AllocatePositionedRun(run.Font, run.Glyphs.Length);
		Span<ushort> glyphs = positionedRun.Glyphs;
		Span<SKPoint> positions = positionedRun.Positions;
		for (int index = 0; index < run.Glyphs.Length; index++)
		{
			glyphs[index] = run.Glyphs[index];
			positions[index] = new SKPoint(x + run.Points[index].X, baseline + run.Points[index].Y);
		}
		using SKTextBlob? blob = builder.Build();
		if (blob != null)
		{
			canvas.DrawText(blob, 0f, 0f, paint);
		}
	}

	public void Dispose()
	{
		_wordCache.Clear();
		foreach (SKShaper shaper in _shapers.Values)
		{
			shaper.Dispose();
		}
		foreach (SKFont font in _fonts.Values)
		{
			font.Dispose();
		}
		foreach (SKTypeface typeface in _ownedTypefaces)
		{
			typeface.Dispose();
		}
		_shapers.Clear();
		_fonts.Clear();
		_ownedTypefaces.Clear();
	}
}
