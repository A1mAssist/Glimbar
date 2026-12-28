using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class IdlePainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private (DateTime Date, CultureInfo Culture, string Text) _idleDate;

	internal void DrawIdleFace(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		if (Side is IslandSide.Left or IslandSide.Right)
			DrawSideIdleFace(canvas, bounds, opacity, content, now);
		else
			DrawTopIdleFace(canvas, bounds, opacity, content, now);
	}

	private void DrawTopIdleFace(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		float left = bounds.Left + 14f;
		float right = bounds.Right - (content.Privacy.Any ? 24f : 14f);
		float centerX = (left + right) / 2f;
		float baseline = bounds.MidY + 4.5f;
		byte alpha = (byte)(255f * opacity);
		switch (content.Idle.Face)
		{
			case IdleFaceKind.Time:
				DrawIdleClock(canvas, centerX, baseline, SKTextAlign.Center, now, opacity);
				break;
			case IdleFaceKind.Date:
				_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
				DrawText(canvas, FormatIdleDate(now), centerX, baseline, SKTextAlign.Center, _captionFont, _textPaint);
				break;
			case IdleFaceKind.Weather:
				DrawIdleWeather(canvas, centerX, bounds.MidY, baseline, content.Weather, now, opacity, true);
				break;
			case IdleFaceKind.TimeWeather:
				DrawIdleClock(canvas, left + 2f, baseline, SKTextAlign.Left, now, opacity);
				DrawIdleWeather(canvas, right - 2f, bounds.MidY, baseline, content.Weather, now, opacity, false);
				break;
			case IdleFaceKind.Battery:
				DrawIdleBattery(canvas, centerX, bounds.MidY, baseline, content, now, opacity);
				break;
			case IdleFaceKind.Computer:
				DrawIdleCpuAndRam(canvas, left + 2f, right - 2f, baseline, content.Stats, opacity);
				break;
			case IdleFaceKind.NextEvent:
				DrawIdleCalendar(canvas, left, right, bounds.MidY, baseline, content.Events, now, opacity);
				break;
			case IdleFaceKind.Pet:
				DrawIdlePet(canvas, bounds, content.Idle, opacity);
				break;
		}
	}

	private void DrawSideIdleFace(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		float midX = bounds.MidX;
		float iconY = bounds.Top + bounds.Width / 2f;
		byte alpha = (byte)(255f * opacity);
		switch (content.Idle.Face)
		{
			case IdleFaceKind.Time:
			case IdleFaceKind.TimeWeather:
				DrawStackedStatusValue(canvas, bounds, TimeFormatSetting.SplitTime(now).Digits, opacity);
				break;
			case IdleFaceKind.Date:
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Calendar, midX, iconY, 16f, GetForegroundColor().WithAlpha(alpha));
				DrawCenteredIdleValue(canvas, bounds, now.Day.ToString(), now.ToString("ddd").ToUpperInvariant(), opacity);
				break;
			case IdleFaceKind.Weather:
				if (content.Weather.HasData)
				{
					IconPainter.DrawCenteredIcon(canvas, WeatherPainter.GetWeatherGlyph(content.Weather.GetIconAt(now)), midX, iconY, 16f, GetForegroundColor().WithAlpha(alpha));
					DrawCenteredIdleValue(canvas, bounds, FormatTemperature(content.Weather.Temperature), "", opacity);
				}
				break;
			case IdleFaceKind.Battery:
				if (content.Controls.Power.HasBattery)
				{
					PowerSnapshot powerSnapshot = content.Controls.Power;
					bool powered = powerSnapshot.IsCharging || powerSnapshot.OnAc;
					SKColor batteryColor = powerSnapshot.Percent <= 15 && !powered ? _warningOrange : GetForegroundColor();
					byte iconAlpha = (byte)(255f * opacity);
					BatteryGlyphPainter.Draw(canvas, new SKPoint(midX, iconY), 1f, powerSnapshot.Percent, powered,
						batteryColor.WithAlpha(iconAlpha), BatteryGlyphPainter.ChargeFill.WithAlpha(iconAlpha),
						Theme.Pill.WithAlpha(iconAlpha), _fillPaint, _hairlineStrokePaint);
					DrawCenteredIdleValue(canvas, bounds, powerSnapshot.Percent.ToString(), "%", opacity);
				}
				break;
			case IdleFaceKind.Computer:
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Cpu, midX, iconY, 16f, GetForegroundColor().WithAlpha(alpha));
				bool sampled = content.Stats != StatsSnapshot.Empty && content.Stats.CpuAvailable;
				DrawCenteredIdleValue(canvas, bounds, sampled ? $"{content.Stats.Cpu:0}" : "–", "%", opacity);
				break;
			case IdleFaceKind.NextEvent:
				{
					CalendarEvent? nextEvent = GetNextCalendarEvent(content.Events, now);
					if (nextEvent is not null)
					{
						IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Calendar, midX, iconY, 16f, GetAccentColor().WithAlpha(alpha));
						DrawCenteredIdleValue(canvas, bounds, FormatEventCountdown(nextEvent.Start, now), "", opacity);
					}
					break;
				}
			case IdleFaceKind.Pet:
				DrawSideIdlePet(canvas, bounds, content.Idle, opacity);
				break;
		}
	}

	private void DrawCenteredIdleValue(SKCanvas canvas, SKRect bounds, string primary, string secondary, float opacity)
	{
		float baseline = bounds.MidY + 10f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, primary, bounds.MidX, baseline, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		if (secondary.Length != 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, secondary, bounds.MidX, baseline + 15f, SKTextAlign.Center, _captionFont, _textPaint);
		}
	}

	private void DrawIdleClock(SKCanvas canvas, float x, float baseline, SKTextAlign alignment, DateTimeOffset now, float opacity)
	{
		var (digits, suffix) = TimeFormatSetting.SplitTime(now);
		float digitsWidth = MeasureTextWidth(_monoCaptionFont, digits);
		float suffixWidth = suffix.Length > 0 ? 3f + MeasureTextWidth(_captionFont, suffix) : 0f;
		float left = alignment switch
		{
			SKTextAlign.Center => x - (digitsWidth + suffixWidth) / 2f,
			SKTextAlign.Right => x - digitsWidth - suffixWidth,
			_ => x,
		};
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, digits, left, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		if (suffix.Length != 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, suffix, left + digitsWidth + 3f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private string FormatIdleDate(DateTimeOffset now)
	{
		CultureInfo currentCulture = CultureInfo.CurrentCulture;
		if (_idleDate.Date == now.Date && ReferenceEquals(_idleDate.Culture, currentCulture) && currentCulture.IsReadOnly)
			return _idleDate.Text;
		string datePattern = currentCulture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
		string date = (now.ToString("ddd", currentCulture) + " " + now.ToString(datePattern, currentCulture)).ToUpper(currentCulture);
		_idleDate = (now.Date, currentCulture, date);
		return date;
	}

	private static string FormatTemperature(double temperature) => $"{(int)Math.Round(temperature)}°";

	private void DrawIdleWeather(SKCanvas canvas, float anchorX, float centerY, float baseline, WeatherSnapshot weather, DateTimeOffset now, float opacity, bool centered)
	{
		if (!weather.HasData)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Cloud, centered ? anchorX : anchorX - 8f, centerY, 15f, GetMutedTextColor(128, opacity));
			return;
		}
		string temperature = FormatTemperature(weather.Temperature);
		float temperatureWidth = MeasureTextWidth(_monoCaptionFont, temperature);
		float left = centered ? anchorX - (20f + temperatureWidth) / 2f : anchorX - 15f - 5f - temperatureWidth;
		IconPainter.DrawCenteredIcon(canvas, WeatherPainter.GetWeatherGlyph(weather.GetIconAt(now)), left + 7.5f, centerY, 15f, GetForegroundColor().WithAlpha((byte)(230f * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, temperature, left + 15f + 5f, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
	}

	private void DrawIdleBattery(SKCanvas canvas, float centerX, float centerY, float baseline, PanelContent content, DateTimeOffset now, float opacity)
	{
		PowerSnapshot powerSnapshot = content.Controls.Power;
		if (!powerSnapshot.HasBattery)
		{
			DrawIdleClock(canvas, centerX, baseline, SKTextAlign.Center, now, opacity);
			return;
		}
		string percent = $"{powerSnapshot.Percent}%";
		float percentWidth = MeasureTextWidth(_monoCaptionFont, percent);
		float left = centerX - (24f + percentWidth) / 2f;
		bool powered = powerSnapshot.IsCharging || powerSnapshot.OnAc;
		SKColor batteryColor = powerSnapshot.Percent <= 15 && !powered ? _warningOrange : GetForegroundColor();
		byte iconAlpha = (byte)(255f * opacity);
		BatteryGlyphPainter.Draw(canvas, new SKPoint(left + 10f, centerY), 1f, powerSnapshot.Percent, powered,
			batteryColor.WithAlpha(iconAlpha), BatteryGlyphPainter.ChargeFill.WithAlpha(iconAlpha),
			Theme.Pill.WithAlpha(iconAlpha), _fillPaint, _hairlineStrokePaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, percent, left + 24f, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
	}

	private void DrawIdleCpuAndRam(SKCanvas canvas, float left, float right, float baseline, StatsSnapshot stats, float opacity)
	{
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, "CPU", left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string cpu = stats != StatsSnapshot.Empty && stats.CpuAvailable ? $"{stats.Cpu:0}%" : "–";
		DrawText(canvas, cpu, left + MeasureTextWidth(_captionFont, "CPU") + 5f, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		if (stats.CpuTemp is float temperature)
		{
			string reading = WeatherValueConverter.FormatTemperature(temperature, StatsFahrenheit);
			DrawText(canvas, reading, right, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			return;
		}
		string memory = stats != StatsSnapshot.Empty && stats.MemoryAvailable ? $"{stats.Memory:0}%" : "–";
		DrawText(canvas, memory, right, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, "RAM", right - MeasureTextWidth(_monoCaptionFont, memory) - 5f, baseline, SKTextAlign.Right, _captionFont, _textPaint);
	}

	private void DrawIdleCalendar(SKCanvas canvas, float left, float right, float centerY, float baseline, IReadOnlyList<CalendarEvent> events, DateTimeOffset now, float opacity)
	{
		CalendarEvent? nextEvent = GetNextCalendarEvent(events, now);
		if (nextEvent is null)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Nothing else today"), _captionFont, right - left), (left + right) / 2f, baseline, SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}
		string countdown = nextEvent.Start <= now ? GlimbarLocalization.Translate("now") : FormatEventCountdown(nextEvent.Start, now);
		float countdownWidth = MeasureTextWidth(_monoCaptionFont, countdown);
		_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(left + 3f, centerY, 3f, _fillPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, EllipsizeText(nextEvent.Title, _captionFont, right - left - countdownWidth - 18f), left + 11f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, countdown, right, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
	}

	private static CalendarEvent? GetNextCalendarEvent(IReadOnlyList<CalendarEvent> events, DateTimeOffset now) =>
		events.Where(entry => !entry.AllDay && entry.End > now && entry.Start.Date == now.Date).MinBy(entry => entry.Start);

	private static string FormatEventCountdown(DateTimeOffset startsAt, DateTimeOffset now)
	{
		TimeSpan timeSpan = startsAt - now;
		if (timeSpan <= TimeSpan.Zero)
			return GlimbarLocalization.Translate("now");
		if (!(timeSpan.TotalMinutes < 60.0))
			return $"{(int)Math.Round(timeSpan.TotalHours)}h";
		return $"{(int)Math.Ceiling(timeSpan.TotalMinutes)}m";
	}
}
