using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private readonly TextShaperCache _textShaper = new();
	private readonly SKPaint _textPaint = new() { IsAntialias = true };
	private SKFont? _imeFont;
	private SKTextBlob? _imeGlyph;
	private string? _imeGlyphText;
	private SKRect _imeInk;
	private SKTextBlob? _pinyinGlyph;
	private SKRect _pinyinInk;
	private SKFont _primaryFont = CreateTextFont(SKFontStyleWeight.SemiBold, 12.5f);
	private SKFont _secondaryFont = CreateTextFont(SKFontStyleWeight.Normal, 11f);
	private SKFont _labelFont = CreateTextFont(SKFontStyleWeight.Medium, 12.5f);
	private readonly SKFont _timerFont = CreateTimerFont();
	private SKFont _initialFont = CreateTextFont(SKFontStyleWeight.SemiBold, 13f);
	private SKFont _badgeFont = CreateTextFont(SKFontStyleWeight.SemiBold, 10.5f);
	private (DateTime Now, CultureInfo Culture, string Format, string Time, string Date) _clock;
	private (string Label, float Limit, string Text, float Width) _pointerLabel;
	private int _fontEpoch;

	// WinUI's default ToolTip MaxWidth. Windows tooltips wrap at this width instead of ellipsizing.
	internal const float TooltipMaxWidth = 320f;

	public void RefreshLanguageFonts()
	{
		DisposeStaticFrame();
		_fontEpoch++;
		_pointerLabel = default;
		_primaryFont.Dispose();
		_secondaryFont.Dispose();
		_labelFont.Dispose();
		_initialFont.Dispose();
		_badgeFont.Dispose();
		_primaryFont = CreateTextFont(SKFontStyleWeight.SemiBold, 12.5f);
		_secondaryFont = CreateTextFont(SKFontStyleWeight.Normal, 11f);
		_labelFont = CreateTextFont(SKFontStyleWeight.Medium, 12.5f);
		_initialFont = CreateTextFont(SKFontStyleWeight.SemiBold, 13f);
		_badgeFont = CreateTextFont(SKFontStyleWeight.SemiBold, 10.5f);
	}

	private static SKFont CreateTextFont(SKFontStyleWeight weight, float size)
	{
		SKTypeface face = FontCatalog.GetTypefaceForCurrentLanguage(weight)
			?? SKTypeface.FromFamilyName("Segoe UI Variable", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
		return new SKFont(face, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = FontCatalog.GetHintingMode(face)
		};
	}

	private static SKFont CreateTimerFont()
	{
		SKTypeface face = FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium) ?? SKTypeface.Default;
		return new SKFont(face, 12f) { Subpixel = true, Hinting = FontCatalog.GetHintingMode(face) };
	}

	private float MeasureText(string text, SKFont font) => _textShaper.MeasureText(text, font);

	private float MeasureTwoLineWidth(string primary, string secondary) =>
		MathF.Ceiling(MathF.Max(MeasureText(primary, _primaryFont), MeasureText(secondary, _secondaryFont)) + 2f * TextInset);

	private void DrawText(SKCanvas canvas, string text, float x, float baseline, SKFont font, SKColor color,
		SKTextAlign alignment = SKTextAlign.Center)
	{
		_textPaint.Color = color;
		_textShaper.DrawText(canvas, text, x, baseline, alignment, font, _textPaint);
	}

	private void DrawTwoLines(SKCanvas canvas, SKRect bounds, string primary, string secondary)
	{
		DrawText(canvas, primary, bounds.MidX, bounds.MidY - 2.5f, _primaryFont, PrimaryColor);
		DrawText(canvas, secondary, bounds.MidX, bounds.MidY + 11.5f, _secondaryFont, SecondaryColor);
	}

	private void DrawInputLanguage(SKCanvas canvas, SKRect bounds, LanguageTag.LanguageTagValue input, float magnification = 1f)
	{
		if (!(magnification > 1.001f))
		{
			DrawInputLanguageContent(canvas, bounds, input);
			return;
		}
		using var restore = new CanvasState(canvas);
		canvas.Scale(magnification, magnification, bounds.MidX, bounds.MidY);
		DrawInputLanguageContent(canvas, bounds, input);
	}

	private void DrawInputLanguageContent(SKCanvas canvas, SKRect bounds, LanguageTag.LanguageTagValue input)
	{
		if (input.IsCompact)
		{
			// While the Chinese/English mode is still being read, keep the layout's default label instead of showing a placeholder dash.
			string label = input.Language;
			if (_imeFont is null)
			{
				var face = FontCatalog.MatchFallbackTypeface("Segoe UI", SKFontStyleWeight.Normal, '中');
				_imeFont = new SKFont(face ?? SKTypeface.Default, Edge == IslandSide.Top ? 13.5f : 15.5f)
				{
					Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.Normal
				};
			}
			if (_imeGlyphText != label)
			{
				_imeGlyph?.Dispose();
				_imeGlyph = SKTextBlob.Create(label, _imeFont);
				_imeGlyphText = label;
				_imeFont.MeasureText(label, out _imeInk);
			}
			bool pinyin = input.InputMethod == "拼";
			_textPaint.Color = PrimaryColor;
			float spacing = pinyin ? (Edge == IslandSide.Top ? MenuInputGlyphSpacing : CompactInputGlyphSpacing) / 2f : 0f;
			canvas.DrawText(_imeGlyph, SnapToPixel(bounds.MidX - spacing - _imeInk.MidX, _renderScale),
				SnapToPixel(bounds.MidY - _imeInk.MidY, _renderScale), _textPaint);
			if (pinyin)
			{
				if (_pinyinGlyph == null)
				{
					_pinyinGlyph = SKTextBlob.Create("拼", _imeFont);
					_imeFont.MeasureText("拼", out _pinyinInk);
				}
				if (Edge == IslandSide.Top) _textPaint.Color = SecondaryColor;
				canvas.DrawText(_pinyinGlyph, SnapToPixel(bounds.MidX + spacing - _pinyinInk.MidX, _renderScale),
					SnapToPixel(bounds.MidY - _pinyinInk.MidY, _renderScale), _textPaint);
			}
			return;
		}
		if (input.Region.Length == 0)
		{
			DrawText(canvas, input.Language, bounds.MidX, bounds.MidY + 4.5f, _primaryFont, PrimaryColor);
			return;
		}
		DrawTwoLines(canvas, bounds, input.Language, input.Region);
	}

	private (string Time, string Date) GetClockText(DateTime now, bool showSeconds = false)
	{
		CultureInfo culture = CultureInfo.CurrentCulture;
		bool twentyFourHours = TimeFormatSetting.Uses24HourClock(TimeFormatSetting.TimeFormatMode, culture);
		string format = showSeconds
			? twentyFourHours ? "HH:mm:ss" : IsVertical ? "h:mm:ss" : "h:mm:ss tt"
			: !IsVertical && TimeFormatSetting.TimeFormatMode == TimeFormatMode.System ? "t"
			: twentyFourHours ? "HH:mm" : IsVertical ? "h:mm" : "h:mm tt";
		// A writable culture can change its date/time patterns in place.
		if (_clock.Now != now || _clock.Format != format || !ReferenceEquals(_clock.Culture, culture) || !culture.IsReadOnly)
		{
			_clock = (now, culture, format, now.ToString(format, culture), now.ToString(IsVertical ? "d MMM" : "d", culture));
		}
		return (_clock.Time, _clock.Date);
	}

	private float MeasureClockWidth(DateTime now, bool seconds)
	{
		if (IsVertical && !seconds) return VerticalClockWidth;
		var (time, date) = GetClockText(now, seconds);
		if (!seconds) return MathF.Max(VerticalClockWidth, MeasureTwoLineWidth(time, date));
		// A proportional digit must not move every app once per second.
		if (IsVertical) return 60f;
		return MathF.Max(VerticalClockWidth, MeasureTwoLineWidth(ClockSampleWithSeconds(), date));
	}

	private string ClockSampleWithSeconds() => _clock.Format == "h:mm:ss tt"
		? "00:00:00 " + _clock.Now.ToString("tt", _clock.Culture) : "00:00:00";

	private void DrawClock(SKCanvas canvas, SKRect bounds, DateTime now, bool showSeconds, float magnification = 1f)
	{
		var (time, date) = GetClockText(now, showSeconds);
		using var restore = new CanvasState(canvas);
		if (magnification > 1.001f)
		{
			canvas.Scale(magnification, magnification, bounds.MidX, bounds.MidY);
		}
		if (IsVertical && showSeconds)
		{
			using var fitted = new CanvasState(canvas);
			float scale = MathF.Min(1f, (bounds.Width - 4f) / MathF.Max(1f, MeasureText(time, _primaryFont)));
			canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
			DrawTwoLines(canvas, bounds, time, date);
			return;
		}
		DrawTwoLines(canvas, bounds, time, date);
	}

	private void DrawPointerLabel(SKCanvas canvas, string label, float anchorX, float barTop, float layoutWidth)
	{
		const float gap = 8f;
		const float minHeight = 28f;
		const float radius = 7f;
		const float verticalPadding = 7f;
		float cardMaxWidth = IsVertical ? 200f : TooltipMaxWidth;
		float limit = cardMaxWidth - 2f * TextInset;
		if (_pointerLabel.Label != label || _pointerLabel.Limit != limit)
		{
			IReadOnlyList<string> lines = WrapPointerLabel(label, limit, text => MeasureText(text, _labelFont));
			float widest = 0f;
			foreach (string line in lines)
				widest = MathF.Max(widest, MeasureText(line, _labelFont));
			_pointerLabel = (label, limit, string.Join('\n', lines), widest);
		}
		string[] textLines = _pointerLabel.Text.Split('\n');
		float lineHeight = MathF.Ceiling(_labelFont.Size * 1.3f);
		float contentHeight = lineHeight * textLines.Length;
		float width = MathF.Min(cardMaxWidth, _pointerLabel.Width + 2f * TextInset);
		float cardHeight = MathF.Max(minHeight, contentHeight + 2f * verticalPadding);
		float halfHeight = cardHeight / 2f;
		using var restore = new CanvasState(canvas);
		SKRect bounds;
		if (IsVertical)
		{
			canvas.Translate(anchorX, barTop - gap);
			canvas.Concat(InverseEdgeTransform);
			bounds = Edge == IslandSide.Left
				? new SKRect(0f, -halfHeight, width, halfHeight)
				: new SKRect(-width, -halfHeight, 0f, halfHeight);
		}
		else
		{
			float left = SnapToPixel(Math.Clamp(anchorX - width / 2f, gap, MathF.Max(gap, layoutWidth - width - gap)), _renderScale);
			float top = SnapToPixel(barTop - gap - cardHeight, _renderScale);
			bounds = new SKRect(left, top, SnapToPixel(left + width, _renderScale), SnapToPixel(barTop - gap, _renderScale));
		}

		SKColor background = _lightSurface ? new SKColor(249, 249, 249, 250) : new SKColor(32, 32, 36, 250);
		SKColor foreground = _lightSurface ? new SKColor(28, 28, 30, 242) : new SKColor(255, 255, 255, 242);
		canvas.DrawRoundRect(bounds, radius, radius, Fill(background));
		PrepareStatusStroke(_lightSurface ? new SKColor(0, 0, 0, 22) : new SKColor(255, 255, 255, 24));
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f, radius - 0.5f, _strokePaint);
		canvas.ClipRect(bounds);
		float textTop = bounds.MidY - contentHeight / 2f;
		SKFontMetrics metrics = _labelFont.Metrics;
		float baselineOffset = (metrics.Ascent + metrics.Descent) / 2f;
		for (int index = 0; index < textLines.Length; index++)
		{
			float lineCenter = textTop + (index + 0.5f) * lineHeight;
			float baseline = lineCenter - baselineOffset;
			DrawText(canvas, textLines[index], bounds.Left + TextInset, baseline, _labelFont, foreground, SKTextAlign.Left);
		}
	}

	/// <summary>
	/// Lays out tooltip text the way Windows does for tray icons: explicit line breaks from the
	/// application's szTip are kept, a line wider than the tooltip wraps at word/CJK boundaries,
	/// and content is never replaced with an ellipsis.
	/// </summary>
	internal static IReadOnlyList<string> WrapPointerLabel(string label, float maxWidth, Func<string, float> measure)
	{
		var lines = new List<string>();
		if (maxWidth <= 0f)
		{
			lines.AddRange(SplitPointerLines(label));
			return lines;
		}
		foreach (string paragraph in SplitPointerLines(label))
		{
			if (paragraph.Length == 0)
			{
				lines.Add(string.Empty);
				continue;
			}
			WrapPointerParagraph(paragraph, maxWidth, measure, lines);
		}
		if (lines.Count == 0)
		{
			lines.Add(string.Empty);
		}
		return lines;
	}

	private static List<string> SplitPointerLines(string label)
	{
		var lines = new List<string>();
		int start = 0;
		for (int index = 0; index < label.Length; index++)
		{
			char character = label[index];
			if (character != '\r' && character != '\n') continue;
			lines.Add(label[start..index].TrimEnd());
			if (character == '\r' && index + 1 < label.Length && label[index + 1] == '\n')
			{
				index++;
			}
			start = index + 1;
		}
		lines.Add(label[start..].TrimEnd());
		// A trailing line break is a terminator, not an empty extra row.
		while (lines.Count > 0 && lines[^1].Length == 0)
		{
			lines.RemoveAt(lines.Count - 1);
		}
		return lines;
	}

	private static void WrapPointerParagraph(string paragraph, float maxWidth, Func<string, float> measure, List<string> lines)
	{
		int[] starts = StringInfo.ParseCombiningCharacters(paragraph);
		int start = 0;
		while (start < starts.Length)
		{
			int end = start;
			int lastBreak = -1;
			while (end < starts.Length)
			{
				int next = end + 1;
				int candidateEnd = next < starts.Length ? starts[next] : paragraph.Length;
				float candidateWidth = measure(paragraph[starts[start]..candidateEnd]);
				if (candidateWidth > maxWidth && end > start)
				{
					break;
				}
				end = next;
				if (end < starts.Length && CanBreakPointerBefore(paragraph, starts, end))
				{
					lastBreak = end;
				}
				if (candidateWidth > maxWidth)
				{
					// A single grapheme wider than the whole line still gets its own row.
					break;
				}
			}
			if (end < starts.Length && CanBreakPointerBefore(paragraph, starts, end))
			{
				lastBreak = end;
			}
			if (end < starts.Length && lastBreak > start)
			{
				end = lastBreak;
			}
			int emittedEnd = end < starts.Length ? starts[end] : paragraph.Length;
			lines.Add(paragraph[starts[start]..emittedEnd].TrimEnd());
			start = end;
			while (start < starts.Length && IsPointerWhitespace(PointerElement(paragraph, starts, start)))
			{
				start++;
			}
		}
	}

	private static bool CanBreakPointerBefore(string text, int[] starts, int index)
	{
		string previous = PointerElement(text, starts, index - 1);
		string next = PointerElement(text, starts, index);
		if (IsPointerClosingPunctuation(next) || IsPointerOpeningPunctuation(previous))
		{
			return false;
		}
		if (IsPointerWhitespace(previous) || IsPointerWhitespace(next))
		{
			return true;
		}
		if (IsPointerWide(previous) || IsPointerWide(next))
		{
			return true;
		}
		return previous is "-" or "/" or "–" or "—";
	}

	private static string PointerElement(string text, int[] starts, int index)
	{
		int start = starts[index];
		int end = index + 1 < starts.Length ? starts[index + 1] : text.Length;
		return text[start..end];
	}

	private static bool IsPointerWhitespace(string element) => element.Length > 0 && char.IsWhiteSpace(element[0]);

	private static bool IsPointerWide(string element)
	{
		if (element.Length == 0 || !Rune.TryGetRuneAt(element, 0, out Rune rune))
		{
			return false;
		}
		int value = rune.Value;
		return value is (>= 0x1100 and <= 0x11FF)
			or (>= 0x2E80 and <= 0xA4CF)
			or (>= 0xAC00 and <= 0xD7AF)
			or (>= 0xF900 and <= 0xFAFF)
			or (>= 0xFE30 and <= 0xFE6F)
			or (>= 0xFF00 and <= 0xFFEF)
			or (>= 0x20000 and <= 0x3FFFF);
	}

	private static bool IsPointerClosingPunctuation(string element)
	{
		if (element.Length == 0 || !Rune.TryGetRuneAt(element, 0, out Rune rune))
		{
			return false;
		}
		int value = rune.Value;
		return value == '，' || value == '。' || value == '、' || value == '；' || value == '：'
			|| value == '？' || value == '！' || value == '）' || value == '】' || value == '》'
			|| value == '」' || value == '』' || value == '〉' || value == '〕' || value == '］'
			|| value == '｝' || value == '…' || value == '—' || value == ',' || value == '.'
			|| value == ';' || value == ':' || value == '?' || value == '!' || value == ')'
			|| value == ']' || value == '}' || value == '%';
	}

	private static bool IsPointerOpeningPunctuation(string element)
	{
		if (element.Length == 0 || !Rune.TryGetRuneAt(element, 0, out Rune rune))
		{
			return false;
		}
		int value = rune.Value;
		return value == '（' || value == '【' || value == '《' || value == '「' || value == '『'
			|| value == '〈' || value == '〔' || value == '［' || value == '｛' || value == '('
			|| value == '[' || value == '{' || value == '“' || value == '‘';
	}
}
