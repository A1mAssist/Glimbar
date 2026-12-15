using System;
using System.Globalization;
using System.Collections.Generic;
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

	public void RefreshLanguageFonts()
	{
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

	private void DrawInputLanguage(SKCanvas canvas, SKRect bounds, LanguageTag.LanguageTagValue input)
	{
		if (input.IsCompact)
		{
			string label = input.Language;
			if (_imeFont is null)
			{
				var face = FontCatalog.MatchFallbackTypeface("Segoe UI", SKFontStyleWeight.Normal, label[0]);
				_imeFont = new SKFont(face ?? SKTypeface.Default, 15.5f)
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
			float spacing = pinyin ? CompactInputGlyphSpacing / 2f : 0f;
			canvas.DrawText(_imeGlyph, SnapToPixel(bounds.MidX - spacing - _imeInk.MidX, _renderScale),
				SnapToPixel(bounds.MidY - _imeInk.MidY, _renderScale), _textPaint);
			if (pinyin)
			{
				if (_pinyinGlyph == null)
				{
					_pinyinGlyph = SKTextBlob.Create("拼", _imeFont);
					_imeFont.MeasureText("拼", out _pinyinInk);
				}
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
		string sample = _clock.Format == "h:mm:ss tt" ? "00:00:00 " + now.ToString("tt", _clock.Culture) : "00:00:00";
		return MathF.Max(VerticalClockWidth, MeasureTwoLineWidth(sample, date));
	}

	private void DrawClock(SKCanvas canvas, SKRect bounds, DateTime now, bool showSeconds)
	{
		var (time, date) = GetClockText(now, showSeconds);
		if (IsVertical && showSeconds)
		{
			using var restore = new CanvasState(canvas);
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
		const float height = 28f;
		const float radius = 7f;
		const float cardMaxWidth = 320f;
		float limit = (IsVertical ? 200f : cardMaxWidth) - 2f * TextInset;
		if (_pointerLabel.Label != label || _pointerLabel.Limit != limit)
		{
			var lines = new List<string>();
			float widest = 0f;
			foreach (string paragraph in label.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				if (lines.Count > 0 && MeasureText(paragraph, _labelFont) <= limit)
				{
					lines.Add(paragraph);
					widest = MathF.Max(widest, MeasureText(paragraph, _labelFont));
					continue;
				}
				foreach (string fitted in WrapPointerText(paragraph, limit))
				{
					float measured = MeasureText(fitted, _labelFont);
					lines.Add(fitted);
					widest = MathF.Max(widest, measured);
				}
			}
			_pointerLabel = (label, limit, string.Join('\n', lines), widest);
		}
		string[] textLines = _pointerLabel.Text.Split('\n');
		float lineHeight = _labelFont.Size * 1.25f;
		float contentHeight = lineHeight * textLines.Length;
		float width = MathF.Min(cardMaxWidth, _pointerLabel.Width + 2f * TextInset);
		float cardHeight = MathF.Max(height, contentHeight + 2f * 6f);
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

		SKColor background = s_lightSurface ? new SKColor(249, 249, 249, 250) : new SKColor(32, 32, 36, 250);
		SKColor foreground = s_lightSurface ? new SKColor(28, 28, 30, 242) : new SKColor(255, 255, 255, 242);
		canvas.DrawRoundRect(bounds, radius, radius, Fill(background));
		PrepareStatusStroke(s_lightSurface ? new SKColor(0, 0, 0, 22) : new SKColor(255, 255, 255, 24));
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f, radius - 0.5f, _strokePaint);
		canvas.ClipRect(bounds);
		for (int index = 0; index < textLines.Length; index++)
		{
			float baseline = bounds.MidY + (index - (textLines.Length - 1) / 2f) * lineHeight + _labelFont.Size * 0.36f;
			DrawText(canvas, textLines[index], bounds.Left + TextInset, baseline, _labelFont, foreground, SKTextAlign.Left);
		}
	}

	private IEnumerable<string> WrapPointerText(string paragraph, float maxWidth)
	{
		var starts = System.Globalization.StringInfo.ParseCombiningCharacters(paragraph);
		if (starts.Length == 0)
		{
			yield return string.Empty;
			yield break;
		}
		int lineStart = 0;
		int lastBreak = 0;
		for (int index = 1; index <= starts.Length; index++)
		{
			bool isBreak = index == starts.Length
				|| char.IsWhiteSpace(paragraph[starts[index - 1]])
				|| (index < starts.Length && char.IsPunctuation(paragraph[starts[index]]));
			if (!isBreak) continue;
			int end = index < starts.Length ? starts[index] : paragraph.Length;
			string candidate = paragraph[starts[lineStart]..end].TrimEnd();
			if (MeasureText(candidate, _labelFont) > maxWidth && index > lineStart + 1)
			{
				if (lastBreak > lineStart)
				{
					int lastBreakEnd = starts[lastBreak + 1] <= paragraph.Length ? starts[lastBreak + 1] : paragraph.Length;
					yield return paragraph[starts[lineStart]..lastBreakEnd].TrimEnd();
					lineStart = lastBreak;
				}
				else
				{
					int fit = index - 1;
					while (fit > lineStart + 1 && MeasureText(paragraph[starts[lineStart]..starts[fit]].TrimEnd(), _labelFont) > maxWidth) fit--;
					int fitEnd = fit < starts.Length ? starts[fit] : paragraph.Length;
					yield return paragraph[starts[lineStart]..fitEnd].TrimEnd() + "…";
					lineStart = fit;
				}
				lastBreak = lineStart;
			}
			if (index < starts.Length) lastBreak = index;
		}
			if (starts[lineStart] < paragraph.Length)
			{
				yield return paragraph[starts[lineStart]..].TrimEnd();
			}
	}
}
