using System;
using System.Globalization;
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

	private void DrawPointerLabel(SKCanvas canvas, string label, float anchorX, float barTop, float layoutWidth, SKImage? icon = null)
	{
		const float gap = 8f;
		const float horizontalLimit = 420f;
		bool rich = icon != null;
		const float cardPadding = 11f;
		const float cardIconSize = 28f;
		const float cardIconGap = 10f;
		float height = rich ? 44f : 28f;
		float radius = rich ? 10f : 14f;
		float textInset = rich ? cardPadding + cardIconSize + cardIconGap : TextInset;
		float rightInset = rich ? 14f : TextInset;
		float limit = (IsVertical ? 200f : horizontalLimit) - textInset - rightInset;
		if (_pointerLabel.Label != label || _pointerLabel.Limit != limit)
		{
			string fitted = FitPointerLabel(label, limit);
			_pointerLabel = (label, limit, fitted, MeasureText(fitted, _labelFont));
		}
		var (_, _, text, textWidth) = _pointerLabel;
		float width = textWidth + textInset + rightInset;
		float halfHeight = height / 2f;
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
			float left = Math.Clamp(anchorX - width / 2f, gap, MathF.Max(gap, layoutWidth - width - gap));
			bounds = new SKRect(left, barTop - gap - height, left + width, barTop - gap);
		}

		SKColor background = s_lightSurface ? new SKColor(249, 249, 249, 250) : new SKColor(32, 32, 36, 250);
		SKColor foreground = s_lightSurface ? new SKColor(28, 28, 30, 242) : new SKColor(255, 255, 255, 242);
		canvas.DrawRoundRect(bounds, radius, radius, Fill(background));
		PrepareStatusStroke(s_lightSurface ? new SKColor(0, 0, 0, 22) : new SKColor(255, 255, 255, 24));
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f, radius - 0.5f, _strokePaint);
		canvas.ClipRect(SKRect.Inflate(bounds, -12f, 0f));
		float textX = bounds.Left + textInset;
		if (rich)
		{
			SKRect iconBounds = SKRect.Create(bounds.Left + cardPadding, bounds.MidY - cardIconSize / 2f, cardIconSize, cardIconSize);
			int pixels = Math.Max(1, (int)MathF.Round(cardIconSize * _renderScale));
			DrawIconImage(canvas, GetFittedTrayIcon(icon!, pixels), iconBounds);
		}
		DrawText(canvas, text, rich ? textX : bounds.MidX, bounds.MidY + _labelFont.Size * 0.36f, _labelFont, foreground,
			rich ? SKTextAlign.Left : SKTextAlign.Center);
	}

	private string FitPointerLabel(string text, float maxWidth)
	{
		string fitted = _textShaper.Ellipsize(text, _labelFont, maxWidth);
		if (fitted == text || fitted.Length == 0) return fitted;
		int separator = fitted.LastIndexOf(" · ", StringComparison.Ordinal);
		return fitted[..(separator > 0 ? separator : fitted.Length - 1)].TrimEnd(' ', '·') + "…";
	}
}
