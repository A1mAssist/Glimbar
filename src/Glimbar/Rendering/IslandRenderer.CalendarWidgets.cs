using System;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private readonly SKColor[] _calendarDayGradientColors = new SKColor[2];
	private SKShader? _calendarDayGradientShader;
	private (SKRect Track, float Fraction, SKColor Start, SKColor End) _calendarDayGradientKey;

	private void ClearCalendarDayGradientShader()
	{
		_calendarDayGradientShader?.Dispose();
		_calendarDayGradientShader = null;
	}

	private void DrawCalendarWidget(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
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
		SKColor dayStart = GetForegroundColor().WithAlpha((byte)(48f * opacity));
		SKColor dayEnd = GetForegroundColor().WithAlpha((byte)(208f * opacity));
		var dayKey = (dayTrack, dayFraction, dayStart, dayEnd);
		if (_calendarDayGradientShader is null || _calendarDayGradientKey != dayKey)
		{
			_calendarDayGradientShader?.Dispose();
			_calendarDayGradientColors[0] = dayStart;
			_calendarDayGradientColors[1] = dayEnd;
			_calendarDayGradientShader = SKShader.CreateLinearGradient(new SKPoint(dayTrack.Left, 0f), new SKPoint(dayTrack.Left + dayTrack.Width * dayFraction + 0.01f, 0f), _calendarDayGradientColors, SKShaderTileMode.Clamp);
			_calendarDayGradientKey = dayKey;
		}
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = _calendarDayGradientShader;
		DrawRoundRect(canvas, new SKRect(dayTrack.Left, dayTrack.Top, dayTrack.Left + dayTrack.Width * dayFraction, dayTrack.Bottom), 1.25f, _fillPaint);
		_fillPaint.Shader = null;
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
			shortestDayName = ((shortestDayName.Length > 2) ? shortestDayName.Substring(0, 2) : shortestDayName);
			_textPaint.Color = (isToday ? GetAccentColor().WithAlpha(alpha) : GetMutedTextColor((int)(byte)(isWeekend ? 89 : 128), opacity));
			DrawText(canvas, shortestDayName, centerX, bounds.Top + 48f, SKTextAlign.Center, _captionFont, _textPaint);
			_textPaint.Color = (isToday ? GetForegroundColor().WithAlpha(alpha) : GetForegroundColor().WithAlpha((byte)((float)(isWeekend ? 112 : 176) * opacity)));
			DrawText(canvas, date.Day.ToString(), centerX, bounds.Top + 62f, SKTextAlign.Center, isToday ? _bodyFont : _captionFont, _textPaint);
		}
	}

	private static string FormatCalendarEventTime(CalendarEvent calendarEvent, DateTimeOffset now)
	{
		if (calendarEvent.AllDay)
		{
			if (!(calendarEvent.Start.Date == now.Date))
			{
				return calendarEvent.Start.ToString("ddd");
			}
			return GlimbarLocalization.Translate("All day");
		}
		if (calendarEvent.Start <= now)
		{
			return GlimbarLocalization.Translate("now");
		}
		TimeSpan untilStart = calendarEvent.Start - now;
		if (untilStart < TimeSpan.FromMinutes(60L))
		{
			return GlimbarLocalization.TranslateFormat("in {0} min", Math.Max(1, (int)Math.Ceiling(untilStart.TotalMinutes)));
		}
		return global::Glimbar.Core.Formatting.TimeFormatSetting.FormatRelativeTime(calendarEvent.Start, now);
	}

	private void DrawTimeProgressWidget(SKCanvas canvas, SKRect bounds, float opacity, DateTimeOffset now)
	{
		TimeProgress progress = global::Glimbar.Core.Widgets.Data.TimeProgress.FromDateTime(now.DateTime, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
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

	private void DrawCountdownWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras, DateTimeOffset now)
	{
		RegisterHit(IslandHit.WidgetSettings, bounds);
		if (extras.CountdownDate is DateOnly targetDate)
		{
			byte alpha = (byte)(255f * opacity);
			float left = bounds.Left + 12f;
			float right = bounds.Right - 12f;
			int daysRemaining = global::Glimbar.Core.Widgets.Data.IsoDate.DaysBetween(targetDate, DateOnly.FromDateTime(now.DateTime));
			var (dayLabel, daySuffix) = ((daysRemaining > 1) ? (daysRemaining.ToString(), GlimbarLocalization.Translate("days to go")) : (daysRemaining switch
			{
				0 => (GlimbarLocalization.Translate("Today"), ""),
				1 => ("1", GlimbarLocalization.Translate("day to go")),
				-1 => ("1", GlimbarLocalization.Translate("day ago")),
				_ => ((-daysRemaining).ToString(), GlimbarLocalization.Translate("days ago")),
			}));
			_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
			DrawText(canvas, dayLabel, left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, daySuffix, left + MeasureTextWidth(_largeTitleFont, dayLabel) + 5f, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
			string title = extras.CountdownTitle.Trim();
			if (title.Length == 0) title = GlimbarLocalization.Translate("Countdown");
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
}
