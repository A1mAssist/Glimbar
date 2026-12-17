using System;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKShader? _weatherIconGlowShader;
	private (SKRect Bounds, SKColor Color, float Opacity) _weatherIconGlowKey;
	private SKShader? _weatherCornerGlowShader;
	private (SKRect Bounds, SKColor Color, float Opacity) _weatherCornerGlowKey;

	private void ClearWeatherGlowShaders()
	{
		_weatherIconGlowShader?.Dispose();
		_weatherIconGlowShader = null;
		_weatherCornerGlowShader?.Dispose();
		_weatherCornerGlowShader = null;
	}

	private void DrawWeatherWidget(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather)
	{
		WeatherIcon weatherIcon = weather.GetIconAt(DateTimeOffset.UtcNow);
		if (WeatherStyleSetting.Style == WeatherStyle.Minimal)
		{
			DrawMinimalWeather(canvas, bounds, opacity, weather, weatherIcon);
		}
		else
		{
			DrawColourfulWeather(canvas, bounds, opacity, weather, weatherIcon);
		}
	}

	private void DrawMinimalWeather(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, WeatherIcon icon)
	{
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		if (!weather.HasData)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.CloudSun, left + 10f, bounds.MidY, 20f, GetMutedTextColor(153, opacity));
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Weather"), left + 28f, bounds.MidY - 2f, SKTextAlign.Left, _bodyFont, _textPaint);
			DrawText(canvas, EllipsizeText(GetWeatherStatusMessage(weather), _captionFont, right - (left + 28f)), left + 28f, bounds.MidY + 14f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		string temperatureUnit = (weather.Fahrenheit ? "°F" : "°");
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, $"{Math.Round(weather.Temperature)}{temperatureUnit}", left, bounds.Top + 32f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		IconPainter.DrawCenteredIcon(canvas, GetWeatherGlyph(icon), right - 11f, bounds.Top + 22f, 22f, GetForegroundColor().WithAlpha((byte)(230f * opacity)));
		float footerBaseline = bounds.Bottom - 10f;
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(26f * opacity));
		canvas.DrawRect(SKRect.Create(left, footerBaseline - 19f, right - left, 1f), _fillPaint);
		string highLowText = GlimbarLocalization.TranslateFormat("H {0}°  L {1}°", Math.Round(weather.High), Math.Round(weather.Low));
		float highLowWidth = MeasureTextWidth(_captionFont, highLowText);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, highLowText, right, footerBaseline, SKTextAlign.Right, _captionFont, _textPaint);
		float conditionWidth = right - left - highLowWidth - 8f;
		string conditionAndPlace = (weather.Guessed ? (GetWeatherConditionLabel(icon) + " · " + GlimbarLocalization.TranslateFormat("near {0}", weather.Place)) : (GetWeatherConditionLabel(icon) + " · " + weather.Place));
		DrawText(canvas, (MeasureTextWidth(_captionFont, conditionAndPlace) <= conditionWidth) ? conditionAndPlace : EllipsizeText(GetWeatherConditionLabel(icon), _captionFont, conditionWidth), left, footerBaseline, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private static GlimbarIcon GetWeatherGlyph(WeatherIcon icon)
	{
		return icon switch
		{
			WeatherIcon.Sun => GlimbarIcon.Sun,
			WeatherIcon.Moon => GlimbarIcon.Moon,
			WeatherIcon.PartlyCloudy => GlimbarIcon.CloudSun,
			WeatherIcon.PartlyCloudyNight => GlimbarIcon.CloudMoon,
			WeatherIcon.Fog => GlimbarIcon.CloudFog,
			WeatherIcon.Rain => GlimbarIcon.CloudRain,
			WeatherIcon.Snow => GlimbarIcon.CloudSnow,
			WeatherIcon.Storm => GlimbarIcon.CloudLightning,
			_ => GlimbarIcon.Cloud,
		};
	}

	private static string GetWeatherStatusMessage(WeatherSnapshot weather)
	{
		string status = weather.Note;
		if (!(status == "loading"))
		{
			if (!(status == "offline"))
			{
				if (status == "nolocation")
				{
					return GlimbarLocalization.Translate("Turn on Windows location or pick a city in settings");
				}
				if (status == "notfound")
				{
					return GlimbarLocalization.Translate("Place not found, pick one in settings");
				}
				return GlimbarLocalization.Translate("Set a city in settings");
			}
			return GlimbarLocalization.Translate("No connection right now");
		}
		return GlimbarLocalization.Translate("Looking outside…");
	}

	private void DrawColourfulWeather(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, WeatherIcon icon)
	{
		byte alpha = (byte)(255f * opacity);
		if (!weather.HasData)
		{
			DrawAnimatedWeatherIcon(canvas, WeatherIcon.PartlyCloudy, bounds.Left + 28f, bounds.MidY, opacity * 0.5f, true);
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Weather"), bounds.Left + 56f, bounds.MidY - 2f, SKTextAlign.Left, _bodyFont, _textPaint);
			string statusMessage = GetWeatherStatusMessage(weather);
			DrawText(canvas, EllipsizeText(statusMessage, _captionFont, bounds.Right - 8f - (bounds.Left + 56f)), bounds.Left + 56f, bounds.MidY + 14f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		SKColor iconColor = GetWeatherIconColor(icon);
		canvas.Save();
		ClipRoundRect(canvas, bounds, ScaleByPanelFactor(16f));
		var iconGlowKey = (bounds, iconColor, opacity);
		if (_weatherIconGlowShader is null || _weatherIconGlowKey != iconGlowKey)
		{
			_weatherIconGlowShader?.Dispose();
			_weatherIconGlowShader = SKShader.CreateRadialGradient(new SKPoint(bounds.Left + 18f, bounds.Top + 14f), bounds.Width * 0.85f, new SKColor[3]
			{
				iconColor.WithAlpha((byte)(140f * opacity)),
				iconColor.WithAlpha((byte)(38f * opacity)),
				iconColor.WithAlpha(0)
			}, new float[3] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp);
			_weatherIconGlowKey = iconGlowKey;
		}
		var cornerKey = (bounds, _seriesBlue, opacity);
		if (_weatherCornerGlowShader is null || _weatherCornerGlowKey != cornerKey)
		{
			_weatherCornerGlowShader?.Dispose();
			_weatherCornerGlowShader = SKShader.CreateRadialGradient(new SKPoint(bounds.Right, bounds.Bottom), bounds.Width * 0.7f, new SKColor[2]
			{
				_seriesBlue.WithAlpha((byte)(30f * opacity)),
				_seriesBlue.WithAlpha(0)
			}, SKShaderTileMode.Clamp);
			_weatherCornerGlowKey = cornerKey;
		}
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = _weatherIconGlowShader;
		canvas.DrawRect(bounds, _fillPaint);
		_fillPaint.Shader = _weatherCornerGlowShader;
		canvas.DrawRect(bounds, _fillPaint);
		_fillPaint.Shader = null;
		canvas.Restore();
		bool animateIcon = !ReduceMotion && _animationClock - _widgetPanelOpenedAt < 12.0;
		DrawAnimatedWeatherIcon(canvas, icon, bounds.Left + 26f, bounds.Top + 24f, opacity, !animateIcon);
		if (animateIcon)
		{
			RequestAnimationFrameIfMotionEnabled("DrawColourfulWeather");
		}
		string temperatureUnit = (weather.Fahrenheit ? "°F" : "°");
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, $"{Math.Round(weather.Temperature)}{temperatureUnit}", bounds.Left + 50f, bounds.Top + 32f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		string highLowText = GlimbarLocalization.TranslateFormat("H {0}°  L {1}°", Math.Round(weather.High), Math.Round(weather.Low));
		float highLowWidth = MeasureTextWidth(_captionFont, highLowText);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, highLowText, bounds.Right - 12f, bounds.Bottom - 10f, SKTextAlign.Right, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(208f * opacity));
		string conditionAndPlace = (weather.Guessed ? (GetWeatherConditionLabel(icon) + " · " + GlimbarLocalization.TranslateFormat("near {0}", weather.Place)) : (GetWeatherConditionLabel(icon) + " · " + weather.Place));
		DrawText(canvas, EllipsizeText(conditionAndPlace, _captionFont, bounds.Width - 24f - highLowWidth - 8f), bounds.Left + 12f, bounds.Bottom - 10f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawAnimatedWeatherIcon(SKCanvas canvas, WeatherIcon icon, float centerX, float centerY, float opacity, bool freezeAnimation)
	{
		float time = freezeAnimation ? 0f : (float)_animationClock;
		bool showSun = icon is WeatherIcon.Sun or WeatherIcon.PartlyCloudy;
		bool offsetCloud = showSun || icon == WeatherIcon.PartlyCloudyNight;
		if (icon == WeatherIcon.PartlyCloudyNight)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Moon, centerX + 5f, centerY - 5f, 14f, GetForegroundColor().WithAlpha((byte)(240f * opacity)), true);
		}
		if (showSun)
		{
			bool fullSun = icon == WeatherIcon.Sun;
			float sunX = fullSun ? centerX : centerX + 5f;
			float sunY = fullSun ? centerY : centerY - 5f;
			float sunRadius = fullSun ? 7f : 5f;
			SKColor sunColor = new SKColor(byte.MaxValue, 204, 77);
			canvas.DrawCircle(sunX, sunY, sunRadius + 1f,
				GetGlowPaintForColor(4f, _nightLightOrange.WithAlpha((byte)(160f * opacity))));
			_fillPaint.Color = sunColor.WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(sunX, sunY, sunRadius, _fillPaint);
			_hairlineStrokePaint.StrokeWidth = 2f;
			_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
			_hairlineStrokePaint.Color = sunColor.WithAlpha((byte)(255f * opacity));
			for (int rayIndex = 0; rayIndex < 8; rayIndex++)
			{
				float angle = (float)rayIndex * MathF.PI / 4f + time * 0.35f;
				float rayX = MathF.Cos(angle);
				float rayY = MathF.Sin(angle);
				canvas.DrawLine(sunX + rayX * (sunRadius + 3f), sunY + rayY * (sunRadius + 3f), sunX + rayX * (sunRadius + 6.5f), sunY + rayY * (sunRadius + 6.5f), _hairlineStrokePaint);
			}
			if (fullSun)
			{
				return;
			}
		}
		if (icon == WeatherIcon.Moon)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Moon, centerX, centerY, 22f, GetForegroundColor().WithAlpha((byte)(240f * opacity)), true);
			for (int starIndex = 0; starIndex < 3; starIndex++)
			{
				float twinkle = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Sin(time * 1.7f + (float)starIndex * 2.1f));
				_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * twinkle * opacity));
				canvas.DrawCircle(centerX + 12f - (float)starIndex * 6f, centerY - 11f + (float)starIndex * 4f, 1.1f, _fillPaint);
			}
			return;
		}
		float cloudOffsetX = MathF.Sin(time * 0.6f) * 1.5f;
		GlimbarIcon cloudIcon = ((icon == WeatherIcon.Fog) ? GlimbarIcon.CloudFog : GlimbarIcon.Cloud);
		byte cloudBrightness = (byte)(icon is WeatherIcon.Rain or WeatherIcon.Storm ? 200 : 238);
		IconPainter.DrawCenteredIcon(canvas, cloudIcon, centerX + cloudOffsetX, centerY + (offsetCloud ? 2f : 0f), 24f, new SKColor(cloudBrightness, cloudBrightness, (byte)Math.Min(255, cloudBrightness + 8)).WithAlpha((byte)(255f * opacity)), icon != WeatherIcon.Fog);
		switch (icon)
		{
			case WeatherIcon.Rain:
				{
					_hairlineStrokePaint.StrokeWidth = 1.6f;
					_hairlineStrokePaint.Color = new SKColor(108, 196, byte.MaxValue).WithAlpha((byte)(255f * opacity));
					for (int dropIndex = 0; dropIndex < 3; dropIndex++)
					{
						float dropOffsetY = (time * 22f + (float)dropIndex * 5f) % 10f;
						float dropX = centerX - 5f + (float)dropIndex * 5f + cloudOffsetX;
						canvas.DrawLine(dropX, centerY + 8f + dropOffsetY, dropX - 1f, centerY + 11f + dropOffsetY, _hairlineStrokePaint);
					}
					break;
				}
			case WeatherIcon.Snow:
				{
					_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
					for (int flakeIndex = 0; flakeIndex < 4; flakeIndex++)
					{
						float flakeOffsetY = (time * 7f + (float)flakeIndex * 3f) % 10f;
						canvas.DrawCircle(centerX - 6f + (float)flakeIndex * 4f + MathF.Sin(time * 2f + (float)flakeIndex) * 1.2f, centerY + 9f + flakeOffsetY, 1.2f, _fillPaint);
					}
					break;
				}
			case WeatherIcon.Storm:
				{
					bool lightningFlash = time % 3.2f < 0.18f;
					IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Zap, centerX + 1f, centerY + 12f, 11f, new SKColor(byte.MaxValue, 204, 77).WithAlpha((byte)((float)(lightningFlash ? 255 : 144) * opacity)), true);
					break;
				}
		}
	}

	private static SKColor GetWeatherIconColor(WeatherIcon icon)
	{
		switch (icon)
		{
			case WeatherIcon.Sun:
				return new SKColor(byte.MaxValue, 159, 10);
			case WeatherIcon.Moon:
			case WeatherIcon.PartlyCloudyNight:
				return new SKColor(94, 92, 230);
			case WeatherIcon.PartlyCloudy:
				return new SKColor(byte.MaxValue, 179, 64);
			case WeatherIcon.Rain:
				return new SKColor(10, 132, byte.MaxValue);
			case WeatherIcon.Snow:
				return new SKColor(159, 231, byte.MaxValue);
			case WeatherIcon.Storm:
				return new SKColor(191, 90, 242);
			default:
				return new SKColor(142, 155, 174);
		}
	}

	private static string GetWeatherConditionLabel(WeatherIcon icon)
	{
		switch (icon)
		{
			case WeatherIcon.Sun:
				return GlimbarLocalization.Translate("Sunny");
			case WeatherIcon.Moon:
				return GlimbarLocalization.Translate("Clear");
			case WeatherIcon.PartlyCloudy:
			case WeatherIcon.PartlyCloudyNight:
				return GlimbarLocalization.Translate("Partly cloudy");
			case WeatherIcon.Fog:
				return GlimbarLocalization.Translate("Fog");
			case WeatherIcon.Rain:
				return GlimbarLocalization.Translate("Rain");
			case WeatherIcon.Snow:
				return GlimbarLocalization.Translate("Snow");
			case WeatherIcon.Storm:
				return GlimbarLocalization.Translate("Storm");
			default:
				return GlimbarLocalization.Translate("Cloudy");
		}
	}
}
