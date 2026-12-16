using System;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPathBuilder? _moonBuilder;

	private void DrawAirQualityTile(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather)
	{
		bool chinaStandard = GlimbarLocalization.CurrentLanguage.Code == "zh-Hans";
		int? displayedAqi = chinaStandard ? weather.ChinaAqi ?? weather.UsAqi : weather.UsAqi ?? weather.ChinaAqi;
		if (displayedAqi is int aqi)
		{
			float left = bounds.Left + 12f;
			float right = bounds.Right - 12f;
			AirBand band = global::Glimbar.Core.Widgets.Data.AirQualityBand.Classify(aqi);
			DrawWidgetCornerLabel(canvas, EllipsizeText(weather.Place, _captionFont, 90f), right, bounds, opacity);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, aqi.ToString(), left, bounds.Top + 31f, SKTextAlign.Left, _monoTitleFont, _textPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, EllipsizeText(GetAirQualityLabel(band, chinaStandard), _captionFont, right - left - MeasureTextWidth(_monoTitleFont, aqi.ToString()) - 10f), right, bounds.Top + 34f, SKTextAlign.Right, _captionFont, _textPaint);
			if (weather.Pm25 is double pm25)
			{
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, $"PM2.5 {pm25:0} µg/m³", left, bounds.Bottom - 8f, SKTextAlign.Left, _captionFont, _textPaint);
			}
			SKRect track = new SKRect(left, bounds.Bottom - 26f, right, bounds.Bottom - 22f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(31f * opacity));
			DrawRoundRect(canvas, track, 2f, _fillPaint);
			float markerX = track.Left + track.Width * Math.Clamp((float)aqi / 350f, 0f, 1f);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(markerX, track.MidY, 3.5f, _fillPaint);
		}
		else
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Wind, (weather.HasData || weather.Note == "loading") ? GlimbarLocalization.Translate("Looking outside…") : GetWeatherStatusMessage(weather), opacity);
		}
	}

	private static string GetAirQualityLabel(AirBand band, bool chinaStandard)
	{
		if (chinaStandard)
		{
			return band switch
			{
				AirBand.Good => GlimbarLocalization.Translate("Excellent"),
				AirBand.Moderate => GlimbarLocalization.Translate("Good"),
				AirBand.SensitiveGroups => GlimbarLocalization.Translate("Light pollution"),
				AirBand.Unhealthy => GlimbarLocalization.Translate("Moderate pollution"),
				AirBand.VeryUnhealthy => GlimbarLocalization.Translate("Heavy pollution"),
				_ => GlimbarLocalization.Translate("Severe pollution"),
			};
		}
		return band switch
		{
			AirBand.Good => GlimbarLocalization.Translate("Good"),
			AirBand.Moderate => GlimbarLocalization.Translate("Moderate"),
			AirBand.SensitiveGroups => GlimbarLocalization.Translate("Unhealthy for some"),
			AirBand.Unhealthy => GlimbarLocalization.Translate("Unhealthy"),
			AirBand.VeryUnhealthy => GlimbarLocalization.Translate("Very unhealthy"),
			_ => GlimbarLocalization.Translate("Hazardous"),
		};
	}

	private void DrawSunTimesTile(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, DateTimeOffset now)
	{
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		MoonState moon = global::Glimbar.Core.Widgets.Data.MoonPhaseCalculator.Compute(now);
		SKPoint moonCenter = new SKPoint(right - 16f, bounds.Top + 26f);
		DrawMoon(canvas, moonCenter, 13f, moon, opacity);
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawText(canvas, EllipsizeText(GetMoonPhaseName(moon.Name), _captionFont, 92f), right, bounds.Bottom - 10f, SKTextAlign.Right, _captionFont, _textPaint);
		if (weather.Sunrise is DateTime sunrise && weather.Sunset is DateTime sunset)
		{
			DateTimeOffset sunriseAtCity = new DateTimeOffset(sunrise, weather.UtcOffset);
			DateTimeOffset sunsetAtCity = new DateTimeOffset(sunset, weather.UtcOffset);
			DrawSunEventTime(canvas, GlimbarIcon.Sunrise, global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(sunriseAtCity.ToOffset(now.Offset)), left, bounds.Top + 26f, opacity);
			DrawSunEventTime(canvas, GlimbarIcon.Sunset, global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(sunsetAtCity.ToOffset(now.Offset)), left, bounds.Top + 50f, opacity);
			return;
		}
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Set a city for sun times"), _captionFont, right - left - 100f), left, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private static string GetMoonPhaseName(string phase) => phase switch
	{
		"New moon" or "Waxing crescent" or "First quarter" or "Waxing gibbous" or
		"Full moon" or "Waning gibbous" or "Last quarter" or "Waning crescent" => GlimbarLocalization.Translate(phase),
		_ => phase
	};

	private void DrawSunEventTime(SKCanvas canvas, GlimbarIcon icon, string timeText, float left, float baseline, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, icon, left + 6f, baseline - 4f, 13f, GetMutedTextColor(176, opacity));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, timeText, left + 17f, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
	}

	private void DrawMoon(SKCanvas canvas, SKPoint center, float radius, MoonState moonState, float opacity)
	{
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(34f * opacity));
		canvas.DrawCircle(center, radius, _fillPaint);
		bool waxing = moonState.Age < 0.5;
		float signedRadius = (float)Math.Cos(Math.PI * 2.0 * moonState.Age) * radius;
		var builder = _moonBuilder ??= new SKPathBuilder();
		builder.Reset();
		SKPoint northPole = new SKPoint(center.X, center.Y - radius);
		builder.MoveTo(northPole);
		builder.ArcTo(new SKRect(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius), -90f, waxing ? 180f : (-180f), forceMoveTo: false);
		float terminatorRadius = Math.Abs(signedRadius);
		SKRect terminator = new SKRect(center.X - terminatorRadius, center.Y - radius, center.X + terminatorRadius, center.Y + radius);
		bool isCrescent = signedRadius > 0f;
		float sweepAngle = ((waxing == isCrescent) ? (-180f) : 180f);
		if (terminatorRadius > 0.01f)
		{
			builder.ArcTo(terminator, 90f, sweepAngle, forceMoveTo: false);
		}
		else
		{
			builder.LineTo(northPole);
		}
		builder.Close();
		using SKPath moon = builder.Detach();
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		canvas.DrawPath(moon, _fillPaint);
	}
}
