using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using CalendarParts = Glimbar.Core.Formatting.DatePartFormatter.CalendarParts;
using DayClockParts = Glimbar.Core.Formatting.DatePartFormatter.DayClockParts;

namespace Glimbar.Rendering.Painters;

internal sealed class CalendarWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private readonly SKColor[] _calendarDayGradientColors = new SKColor[2];
	private SKShader? _calendarDayGradientShader;
	private (SKColor Tone, float Opacity) _calendarDayGradientKey;
	private SKFont? _dayClockFont;
	private SKFont? _dayClockCaptionFont;
	private float _dayClockFontScale = -1f;
	private SKSurface? _dateTileSurface;
	private (float Size, float Width) _dayClockWidthCache;
	private SKSurface? _calendarTileSurface;

	internal TilePicture? RenderDayClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor, string style = "classic")
	{
		float sizeScale = (float)DatePartFormatter.ClampSize(sizePercent) / 100f;
		style = DatePartFormatter.NormalizeStyle(style);
		SKColor ink = ResolveTileInkColor(inkColor);
		TilePicture? tilePicture = GetDateTilePicture(style, now, deviceScale, sizeScale, ink);
		if (tilePicture is not null)
			return tilePicture;
		bool outline = style == "outline";
		EnsureDayClockFont(sizeScale);
		SKFont captionFont = _dayClockFont!;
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

	internal void DrawDayClockWidget(SKCanvas canvas, SKRect bounds, float opacity, DateTimeOffset now)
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

	private TilePicture? GetDateTilePicture(string style, DateTimeOffset now, float deviceScale, float sizeScale, SKColor ink) =>
		style switch
		{
			"bigdate" => GetBigDateTile(now, deviceScale, sizeScale, ink),
			"stacked" => GetStackedDateTile(now, deviceScale, sizeScale, ink),
			"mono" => GetMonoDateTile(now, deviceScale, sizeScale, ink),
			_ => null,
		};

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
				canvas.DrawText(parts.Half, timeLeft + timeWidth + 8f * sizeScale, timeBaseline, SKTextAlign.Left, suffixFont, _textPaint);
			_textPaint.Color = color.WithAlpha((byte)(color.Alpha * 184 / 255));
			DrawCenteredSpacedText(canvas, date, centerX, dateBaseline, dateFont, letterSpacing);
		});
	}

	private static SKTypeface GetDayClockTypeface() =>
		FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Bold) ?? SKTypeface.Default;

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

	private static SKFont CreateDateFont(SKTypeface? face, float size) =>
		new(face ?? SKTypeface.Default, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.Antialias
		};

	internal void DrawCalendarWidget(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		byte alpha = (byte)(255f * opacity);
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		string dayNumber = now.Day.ToString();
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, dayNumber, left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		float dateLabelLeft = left + MeasureTextWidth(_largeTitleFont, dayNumber) + 6f;
		_textPaint.Color = GetAccentColor().WithAlpha(alpha);
		DrawText(canvas, now.ToString("ddd").ToUpperInvariant(), dateLabelLeft, bounds.Top + 19f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, now.ToString("MMM").ToUpperInvariant(), dateLabelLeft, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(115, opacity);
		DrawText(canvas, GlimbarLocalization.TranslateFormat("Week {0}", ISOWeek.GetWeekOfYear(now.DateTime)), right, bounds.Top + 19f, SKTextAlign.Right, _captionFont, _textPaint);
		if (content.Events.Count == 0)
		{
			DrawCalendarWeek(canvas, bounds, left, right, now, opacity);
			return;
		}
		SKRect dayTrack = new SKRect(left, bounds.Bottom - 8f, right, bounds.Bottom - 5.5f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
		DrawRoundRect(canvas, dayTrack, 1.25f, _fillPaint);
		float dayFraction = (float)Math.Clamp(now.TimeOfDay.TotalHours / 24.0, 0.0, 1.0);
		SKColor dayTone = GetForegroundColor().WithAlpha(byte.MaxValue);
		// Opacity stays in the key: modulating paint alpha changes 8-bit gradient rounding.
		var dayKey = (dayTone, opacity);
		if (_calendarDayGradientShader is null || _calendarDayGradientKey != dayKey)
		{
			_calendarDayGradientShader?.Dispose();
			_calendarDayGradientColors[0] = dayTone.WithAlpha((byte)(48f * opacity));
			_calendarDayGradientColors[1] = dayTone.WithAlpha((byte)(208f * opacity));
			_calendarDayGradientShader = SKShader.CreateLinearGradient(new SKPoint(0f, 0f), new SKPoint(1f, 0f), _calendarDayGradientColors, SKShaderTileMode.Clamp);
			_calendarDayGradientKey = dayKey;
		}
		float fillWidth = dayTrack.Width * dayFraction;
		if (fillWidth > 0f)
		{
			float gradientWidth = fillWidth + 0.01f;
			_fillPaint.Color = SKColors.White;
			_fillPaint.Shader = _calendarDayGradientShader;
			int saved = canvas.Save();
			try
			{
				canvas.Translate(dayTrack.Left, 0f);
				canvas.Scale(gradientWidth, 1f);
				canvas.DrawRoundRect(SKRect.Create(0f, dayTrack.Top, fillWidth / gradientWidth, dayTrack.Height),
					1.25f / gradientWidth, 1.25f, _fillPaint);
			}
			finally
			{
				_fillPaint.Shader = null;
				canvas.RestoreToCount(saved);
			}
		}
		float eventBaseline = bounds.Bottom - 16f;
		CalendarEvent firstEvent = content.Events[0];
		bool inProgress = !firstEvent.AllDay && firstEvent.Start <= now && firstEvent.End > now;
		bool startingSoon = !firstEvent.AllDay && firstEvent.Start > now && firstEvent.Start - now <= TimeSpan.FromMinutes(5L);
		bool highlightEvent = inProgress || startingSoon;
		string timeLabel = FormatCalendarEventTime(firstEvent, now);
		float timeWidth = MeasureTextWidth(_monoCaptionFont, timeLabel);
		_fillPaint.Color = (highlightEvent ? GetAccentColor() : _seriesBlue).WithAlpha(alpha);
		DrawRoundRect(canvas, SKRect.Create(left, eventBaseline - 10f, 3f, 13f), 1.5f, _fillPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(firstEvent.Title, _captionFont, right - left - 8f - timeWidth - 8f), left + 8f, eventBaseline, SKTextAlign.Left, _captionFont, _textPaint);
		if (highlightEvent)
		{
			SKRect timeBadge = new SKRect(right - timeWidth - 6f, eventBaseline - 10f, right + 3f, eventBaseline + 3.5f);
			_fillPaint.Color = GetAccentColor().WithAlpha((byte)(56f * opacity));
			DrawRoundRect(canvas, timeBadge, ScaleByPanelFactor(6.5f), _fillPaint);
			_textPaint.Color = GetAccentColor().WithAlpha(alpha);
		}
		else
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
		}
		DrawText(canvas, timeLabel, right - 1.5f, eventBaseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
	}

	private void DrawCalendarWeek(SKCanvas canvas, SKRect bounds, float left, float right, DateTimeOffset now, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		DayOfWeek firstDayOfWeek = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
		DateTime weekStart = now.Date.AddDays(-((now.DayOfWeek - firstDayOfWeek + 7) % 7));
		float columnWidth = (right - left) / 7f;
		for (int column = 0; column < 7; column++)
		{
			DateTime date = weekStart.AddDays(column);
			float centerX = left + columnWidth * ((float)column + 0.5f);
			bool isToday = date == now.Date;
			bool isWeekend = date.DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Saturday;
			if (isToday)
			{
				SKRect todayBounds = SKRect.Create(centerX - 10.5f, bounds.Top + 37f, 21f, 29f);
				float radius = ScaleByPanelFactor(9f);
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(46f * opacity));
				DrawRoundRect(canvas, todayBounds, radius, _fillPaint);
				float dayFraction = (float)Math.Clamp(now.TimeOfDay.TotalHours / 24.0, 0.0, 1.0);
				canvas.Save();
				ClipRoundRect(canvas, todayBounds, radius);
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(76f * opacity));
				canvas.DrawRect(new SKRect(todayBounds.Left, todayBounds.Bottom - todayBounds.Height * dayFraction, todayBounds.Right, todayBounds.Bottom), _fillPaint);
				canvas.Restore();
			}
			string shortestDayName = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(date.DayOfWeek);
			shortestDayName = shortestDayName.Length > 2 ? shortestDayName.Substring(0, 2) : shortestDayName;
			_textPaint.Color = isToday ? GetAccentColor().WithAlpha(alpha) : GetMutedTextColor((int)(byte)(isWeekend ? 89 : 128), opacity);
			DrawText(canvas, shortestDayName, centerX, bounds.Top + 48f, SKTextAlign.Center, _captionFont, _textPaint);
			_textPaint.Color = isToday ? GetForegroundColor().WithAlpha(alpha) : GetForegroundColor().WithAlpha((byte)((float)(isWeekend ? 112 : 176) * opacity));
			DrawText(canvas, date.Day.ToString(), centerX, bounds.Top + 62f, SKTextAlign.Center, isToday ? _bodyFont : _captionFont, _textPaint);
		}
	}

	private static string FormatCalendarEventTime(CalendarEvent calendarEvent, DateTimeOffset now)
	{
		if (calendarEvent.AllDay)
			return calendarEvent.Start.Date == now.Date ? GlimbarLocalization.Translate("All day") : calendarEvent.Start.ToString("ddd");
		if (calendarEvent.Start <= now)
			return GlimbarLocalization.Translate("now");
		TimeSpan untilStart = calendarEvent.Start - now;
		if (untilStart < TimeSpan.FromMinutes(60L))
			return GlimbarLocalization.TranslateFormat("in {0} min", Math.Max(1, (int)Math.Ceiling(untilStart.TotalMinutes)));
		return TimeFormatSetting.FormatRelativeTime(calendarEvent.Start, now);
	}

	internal void DrawTimeProgressWidget(SKCanvas canvas, SKRect bounds, float opacity, DateTimeOffset now)
	{
		TimeProgress progress = TimeProgress.FromDateTime(now.DateTime, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
		(string Label, double Fraction)[] periods =
		{
			(GlimbarLocalization.Translate("Day"), progress.Day),
			(GlimbarLocalization.Translate("Week"), progress.Week),
			(GlimbarLocalization.Translate("Month"), progress.Month),
			(now.Year.ToString(), progress.Year)
		};
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		float labelWidth = periods.Max(period => MeasureTextWidth(_captionFont, period.Label)) + 8f;
		float percentWidth = MeasureTextWidth(_captionFont, "100%") + 6f;
		float rowHeight = (bounds.Height - 16f) / (float)periods.Length;
		for (int row = 0; row < periods.Length; row++)
		{
			var (label, fraction) = periods[row];
			float centerY = bounds.Top + 8f + rowHeight * ((float)row + 0.5f);
			_textPaint.Color = GetMutedTextColor(176, opacity);
			DrawText(canvas, label, left, centerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, $"{fraction * 100.0:0}%", right, centerY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
			SKRect track = new SKRect(left + labelWidth, centerY - 2f, right - percentWidth, centerY + 2f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(31f * opacity));
			DrawRoundRect(canvas, track, 2f, _fillPaint);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(208f * opacity));
			DrawRoundRect(canvas, new SKRect(track.Left, track.Top, track.Left + track.Width * (float)Math.Clamp(fraction, 0.0, 1.0), track.Bottom), 2f, _fillPaint);
		}
	}

	internal void DrawCountdownWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras, DateTimeOffset now)
	{
		RegisterHit(IslandHit.WidgetSettings, bounds);
		if (extras.CountdownDate is DateOnly targetDate)
		{
			byte alpha = (byte)(255f * opacity);
			float left = bounds.Left + 12f;
			float right = bounds.Right - 12f;
			int daysRemaining = IsoDate.DaysBetween(targetDate, DateOnly.FromDateTime(now.DateTime));
			var (dayLabel, daySuffix) = daysRemaining > 1
				? (daysRemaining.ToString(), GlimbarLocalization.Translate("days to go"))
				: daysRemaining switch
				{
					0 => (GlimbarLocalization.Translate("Today"), ""),
					1 => ("1", GlimbarLocalization.Translate("day to go")),
					-1 => ("1", GlimbarLocalization.Translate("day ago")),
					_ => ((-daysRemaining).ToString(), GlimbarLocalization.Translate("days ago")),
				};
			_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
			DrawText(canvas, dayLabel, left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, daySuffix, left + MeasureTextWidth(_largeTitleFont, dayLabel) + 5f, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
			string title = extras.CountdownTitle.Trim();
			if (title.Length == 0)
				title = GlimbarLocalization.Translate("Countdown");
			_textPaint.Color = GetAccentColor().WithAlpha(alpha);
			DrawText(canvas, EllipsizeText(title, _captionFont, right - left - 70f), right, bounds.Top + 19f, SKTextAlign.Right, _captionFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(176, opacity);
			DrawText(canvas, targetDate.ToDateTime(TimeOnly.MinValue).ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture), left, bounds.Bottom - 12f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		else
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Calendar, GlimbarLocalization.Translate("Set a date in Settings"), opacity);
		}
	}

	private void DisposeCalendarSurface(bool disposeShaders)
	{
		_dayClockFont?.Dispose();
		_dayClockCaptionFont?.Dispose();
		_dayClockFont = null;
		_dayClockCaptionFont = null;
		_dayClockFontScale = -1f;
		_dayClockWidthCache = default;
		if (!disposeShaders)
			return;
		_dateTileSurface?.Dispose();
		_dateTileSurface = null;
		_calendarTileSurface?.Dispose();
		_calendarTileSurface = null;
		_calendarDayGradientShader?.Dispose();
		_calendarDayGradientShader = null;
		_calendarDayGradientKey = default;
	}

	internal override void ResetCaches(bool releaseSurfaces) => DisposeCalendarSurface(releaseSurfaces);

	internal override void DisposeResources() => DisposeCalendarSurface(true);
}
