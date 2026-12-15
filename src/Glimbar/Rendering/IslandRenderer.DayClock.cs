using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using SkiaSharp;
using DayClockParts = Glimbar.Core.Formatting.DatePartFormatter.DayClockParts;
using CalendarParts = Glimbar.Core.Formatting.DatePartFormatter.CalendarParts;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public TilePicture? RenderDayClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor, string style = "classic")
	{
		float sizeScale = (float)DatePartFormatter.ClampSize(sizePercent) / 100f;
		style = DatePartFormatter.NormalizeStyle(style);
		SKColor ink = ResolveTileInkColor(inkColor);
		TilePicture? tilePicture = GetDateTilePicture(style, now, deviceScale, sizeScale, ink);
		if (tilePicture is not null)
		{
			return tilePicture;
		}
		bool outline = style == "outline";
		EnsureDayClockFont(sizeScale);
		var captionFont = _dayClockFont;
		DayClockParts parts = DatePartFormatter.FormatDayClock(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		float glyphSize = 43f * sizeScale;
		float spacing = 19f * sizeScale;
		float padding = 10f * sizeScale;
		float width = MeasureDayClockWidth(glyphSize, captionFont, spacing, parts.Time) + padding * 2f;
		float dayBaseline = padding + 44f * sizeScale;
		float dateBaseline = padding + 75f * sizeScale - captionFont.Metrics.Ascent;
		float timeBaseline = padding + 120f * sizeScale - captionFont.Metrics.Ascent;
		float height = timeBaseline + captionFont.Metrics.Descent + padding;
		return RenderTileToReusableSurface(ref _dateTileSurface, width, height, deviceScale, (SKCanvas canvas) =>
		{
			float centerX = width / 2f;
			_textPaint.Color = ink;
			if (outline)
			{
				_textPaint.Style = SKPaintStyle.Stroke;
				_textPaint.StrokeWidth = Math.Max(1f, 1.3f * sizeScale);
			}
			try
			{
				float dayLeft = centerX - PixelGlyphPainter.MeasureText(parts.Day, glyphSize, spacing) / 2f;
				if (outline)
				{
					using SKPath dayPath = new SKPath();
					PixelGlyphPainter.AppendTextPath(dayPath, parts.Day, dayLeft, dayBaseline, glyphSize, spacing);
					canvas.DrawPath(dayPath, _textPaint);
				}
				else
				{
					PixelGlyphPainter.DrawText(canvas, parts.Day, dayLeft, dayBaseline, glyphSize, spacing, _textPaint);
				}
				DrawCenteredSpacedText(canvas, parts.Date, centerX, dateBaseline, captionFont, 0f);
				DrawCenteredSpacedText(canvas, parts.Time, centerX, timeBaseline, captionFont, 0f);
			}
			finally
			{
				_textPaint.Style = SKPaintStyle.Fill;
				_textPaint.StrokeWidth = 0f;
			}
		});
	}

	private void DrawDayClockWidget(SKCanvas canvas, SKRect bounds, float opacity, DateTimeOffset now)
	{
		DayClockParts parts = DatePartFormatter.FormatDayClock(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		if (_dayClockCaptionFont == null)
		{
			_dayClockCaptionFont = new SKFont(GetDayClockTypeface(), 10.5f)
			{
				Subpixel = true,
				Edging = SKFontEdging.SubpixelAntialias
			};
		}
		SKFont captionFont = _dayClockCaptionFont;
		float availableWidth = bounds.Width - 20f;
		float dayWidth = PixelGlyphPainter.MeasureText(parts.Day, 17.7f, 7.8f);
		float scale = dayWidth > availableWidth ? availableWidth / dayWidth : 1f;
		float midX = bounds.MidX;
		canvas.Save();
		canvas.Translate(midX, bounds.Top + 29f);
		canvas.Scale(scale, scale);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		PixelGlyphPainter.DrawText(canvas, parts.Day, (0f - dayWidth) / 2f, 0f, 17.7f, 7.8f, _textPaint);
		canvas.Restore();
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawCenteredSpacedText(canvas, parts.Date, midX, bounds.Top + 47f, captionFont, 0f);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawCenteredSpacedText(canvas, parts.Time, midX, bounds.Bottom - 9f, captionFont, 0f);
	}

	private TilePicture? GetDateTilePicture(string style, DateTimeOffset now, float deviceScale, float sizeScale, SKColor ink)
	{
		return style switch
		{
			"bigdate" => GetBigDateTile(now, deviceScale, sizeScale, ink),
			"stacked" => GetStackedDateTile(now, deviceScale, sizeScale, ink),
			"mono" => GetMonoDateTile(now, deviceScale, sizeScale, ink),
			_ => null,
		};
	}

	private TilePicture? GetBigDateTile(DateTimeOffset now, float deviceScale, float sizeScale, SKColor color)
	{
		CalendarParts parts = DatePartFormatter.FormatCalendar(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		using SKFont dayFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Bold), 104f * sizeScale);
		using SKFont weekdayFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.SemiBold), 22f * sizeScale);
		using SKFont detailsFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal), 16f * sizeScale);

		float padding = 10f * sizeScale;
		float columnGap = 16f * sizeScale;
		float dayWidth = dayFont.MeasureText(parts.Day);
		float columnWidth = Math.Max(dayWidth, dayFont.MeasureText("28"));
		float capHeight = dayFont.Metrics.CapHeight > 0f ? dayFont.Metrics.CapHeight : -dayFont.Metrics.Ascent * 0.72f;
		string weekday = parts.Weekday.ToUpperInvariant();
		string monthYear = parts.Month.ToUpperInvariant() + " " + parts.Year;
		string time = parts.Half.Length > 0 ? $"{parts.Time} {parts.Half}" : parts.Time;
		float detailsWidth = Math.Max(MeasureSpacedText(weekdayFont, weekday, 2.5f * sizeScale), Math.Max(detailsFont.MeasureText(monthYear), detailsFont.MeasureText(time)));
		float width = padding + columnWidth + columnGap + detailsWidth + padding;
		float height = padding + capHeight + padding;
		return RenderTileToReusableSurface(ref _calendarTileSurface, width, height, deviceScale, (SKCanvas canvas) =>
		{
			float dayBaseline = padding + capHeight;
			_textPaint.Color = color;
			canvas.DrawText(parts.Day, padding + (columnWidth - dayWidth) / 2f, dayBaseline, SKTextAlign.Left, dayFont, _textPaint);
			float detailsLeft = padding + columnWidth + columnGap;
			DrawLeftAlignedSpacedText(canvas, weekday, detailsLeft, padding + capHeight * 0.3f, weekdayFont, 2.5f * sizeScale);
			canvas.DrawText(monthYear, detailsLeft, padding + capHeight * 0.64f, SKTextAlign.Left, detailsFont, _textPaint);
			_textPaint.Color = color.WithAlpha((byte)(color.Alpha * 184 / 255));
			canvas.DrawText(time, detailsLeft, dayBaseline, SKTextAlign.Left, detailsFont, _textPaint);
		});
	}

	private TilePicture? GetStackedDateTile(DateTimeOffset now, float deviceScale, float sizeScale, SKColor color)
	{
		CalendarParts parts = DatePartFormatter.FormatCalendar(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		using SKFont weekdayFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.SemiBold), 46f * sizeScale);
		using SKFont dateFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal), 21f * sizeScale);
		using SKFont timeFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Light), 18f * sizeScale);

		float padding = 10f * sizeScale;
		string date = $"{parts.Day.TrimStart('0')} {parts.Month} {parts.Year}";
		string time = parts.Half.Length > 0 ? $"{parts.Time} {parts.Half}" : parts.Time;
		float minimumWidth = Math.Max(weekdayFont.MeasureText("Wednesday"), dateFont.MeasureText("28 September " + parts.Year));
		float width = padding + Math.Max(minimumWidth, Math.Max(weekdayFont.MeasureText(parts.Weekday), timeFont.MeasureText(time))) + padding;
		float weekdayBaseline = padding - weekdayFont.Metrics.Ascent;
		float dateBaseline = weekdayBaseline + weekdayFont.Metrics.Descent + 6f * sizeScale - dateFont.Metrics.Ascent;
		float timeBaseline = dateBaseline + dateFont.Metrics.Descent + 4f * sizeScale - timeFont.Metrics.Ascent;
		float height = timeBaseline + timeFont.Metrics.Descent + padding;
		return RenderTileToReusableSurface(ref _calendarTileSurface, width, height, deviceScale, (SKCanvas canvas) =>
		{
			_textPaint.Color = color;
			canvas.DrawText(parts.Weekday, padding, weekdayBaseline, SKTextAlign.Left, weekdayFont, _textPaint);
			canvas.DrawText(date, padding, dateBaseline, SKTextAlign.Left, dateFont, _textPaint);
			_textPaint.Color = color.WithAlpha((byte)(color.Alpha * 184 / 255));
			canvas.DrawText(time, padding, timeBaseline, SKTextAlign.Left, timeFont, _textPaint);
		});
	}

	private TilePicture? GetMonoDateTile(DateTimeOffset now, float deviceScale, float sizeScale, SKColor color)
	{
		CalendarParts parts = DatePartFormatter.FormatCalendar(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		using SKFont timeFont = CreateDateFont(FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium), 76f * sizeScale);
		using SKFont suffixFont = CreateDateFont(FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium), 22f * sizeScale);
		using SKFont dateFont = CreateDateFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Light), 15f * sizeScale);

		float padding = 10f * sizeScale;
		float letterSpacing = 3f * sizeScale;
		string time = parts.Time.PadLeft(5, '0');
		string date = $"{parts.Weekday.ToUpperInvariant()} · {parts.Day} {parts.Month.ToUpperInvariant()}";
		float timeWidth = timeFont.MeasureText(time);
		float suffixWidth = parts.Half.Length > 0 ? 8f * sizeScale + suffixFont.MeasureText(parts.Half) : 0f;
		float dateWidth = Math.Max(MeasureSpacedText(dateFont, date, letterSpacing), MeasureSpacedText(dateFont, "WEDNESDAY · 28 SEPTEMBER", letterSpacing));
		float width = padding + Math.Max(timeWidth + suffixWidth, dateWidth) + padding;
		float timeBaseline = padding - timeFont.Metrics.Ascent * 0.86f;
		float dateBaseline = timeBaseline + 12f * sizeScale - dateFont.Metrics.Ascent;
		float height = dateBaseline + dateFont.Metrics.Descent + padding;
		return RenderTileToReusableSurface(ref _calendarTileSurface, width, height, deviceScale, (SKCanvas canvas) =>
		{
			float centerX = width / 2f;
			float timeLeft = centerX - (timeWidth + suffixWidth) / 2f;
			_textPaint.Color = color;
			canvas.DrawText(time, timeLeft, timeBaseline, SKTextAlign.Left, timeFont, _textPaint);
			if (parts.Half.Length > 0)
			{
				canvas.DrawText(parts.Half, timeLeft + timeWidth + 8f * sizeScale, timeBaseline, SKTextAlign.Left, suffixFont, _textPaint);
			}
			_textPaint.Color = color.WithAlpha((byte)(color.Alpha * 184 / 255));
			DrawCenteredSpacedText(canvas, date, centerX, dateBaseline, dateFont, letterSpacing);
		});
	}

	private static SKTypeface GetDayClockTypeface()
	{
		return FontCatalog.GetRoundedBoldTypeface() ?? FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Medium) ?? SKTypeface.Default;
	}

	[MemberNotNull(nameof(_dayClockFont))]
	private void EnsureDayClockFont(float scale)
	{
		if (_dayClockFont == null || _dayClockFontScale != scale)
		{
			_dayClockFont?.Dispose();
			_dayClockFont = new SKFont(GetDayClockTypeface(), 18.666666f * scale)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_dayClockFontScale = scale;
		}
	}

	private float MeasureDayClockWidth(float size, SKFont font, float spacing, string formattedTime)
	{
		if (Math.Abs(_dayClockWidthCache.Size - size) > 0.01f)
		{
			float maxWidth = 0f;
			// Reserve a stable width across all weekdays and months.
			for (int dayOffset = 0; dayOffset < 7; dayOffset++)
			{
				DayClockParts sample = DatePartFormatter.FormatDayClock(new DateTimeOffset(2026, 11, 2 + dayOffset, 12, 0, 0, TimeSpan.Zero), TimeFormatMode.Hour24, CultureInfo.InvariantCulture);
				maxWidth = Math.Max(maxWidth, PixelGlyphPainter.MeasureText(sample.Day, size, spacing));
			}
			for (int month = 1; month <= 12; month++)
			{
				DayClockParts sample = DatePartFormatter.FormatDayClock(new DateTimeOffset(2026, month, 28, 12, 0, 0, TimeSpan.Zero), TimeFormatMode.Hour24, CultureInfo.InvariantCulture);
				maxWidth = Math.Max(maxWidth, MeasureSpacedText(font, sample.Date, 0f));
			}
			_dayClockWidthCache = (Size: size, Width: maxWidth);
		}
		return Math.Max(_dayClockWidthCache.Width, MeasureSpacedText(font, formattedTime, 0f));
	}

	private static SKFont CreateDateFont(SKTypeface? face, float size)
	{
		return new SKFont(face ?? SKTypeface.Default, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.Antialias
		};
	}

	private void ResetDayClockResources(bool disposeSurface)
	{
		_dayClockFont?.Dispose();
		_dayClockCaptionFont?.Dispose();
		_dayClockFont = null;
		_dayClockCaptionFont = null;
		_dayClockFontScale = -1f;
		_dayClockWidthCache = default;
		if (disposeSurface)
		{
			_dateTileSurface?.Dispose();
			_dateTileSurface = null;
			DisposeStyledDateSurface();
		}
	}

	private void DisposeStyledDateSurface()
	{
		_calendarTileSurface?.Dispose();
		_calendarTileSurface = null;
	}
}
