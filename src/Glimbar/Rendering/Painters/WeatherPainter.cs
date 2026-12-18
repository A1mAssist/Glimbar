using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class WeatherPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private SKShader? _weatherIconGlowShader;
	private (SKRect Bounds, SKColor Color, float Opacity) _weatherIconGlowKey;
	private SKShader? _weatherCornerGlowShader;
	private (SKRect Bounds, SKColor Color, float Opacity) _weatherCornerGlowKey;
	private SKSurface? _weatherTileSurface;
	private SKFont? _heroFont;
	private SKFont? _subtitleFont;
	private SKFont? _detailFont;
	private float _fontScale = -1f;
	private SKPathBuilder? _moonBuilder;
	private record struct PlainWeatherLines(string Temperature, string Sky, string Place, string Range, GlimbarIcon? Icon);

	internal static string GetWeatherPictureKey(WeatherSnapshot weather) => BuildWeatherLines(weather).ToString();

	private static PlainWeatherLines BuildWeatherLines(WeatherSnapshot weather)
	{
		if (!weather.HasData)
			return new PlainWeatherLines("", GetWeatherStatusMessage(weather), "", "", GlimbarIcon.CloudSun);
		WeatherIcon icon = weather.GetIconAt(DateTimeOffset.UtcNow);
		string unit = weather.Fahrenheit ? "°F" : "°";
		string place = weather.Guessed ? GlimbarLocalization.TranslateFormat("near {0}", weather.Place) : weather.Place;
		string range = GlimbarLocalization.TranslateFormat("H {0}°  L {1}°", Math.Round(weather.High), Math.Round(weather.Low));
		return new PlainWeatherLines($"{Math.Round(weather.Temperature)}{unit}", GetWeatherConditionLabel(icon),
			place.Length > 0 ? place + "  ·  " + range : range, range, GetWeatherGlyph(icon));
	}

	[MemberNotNull(nameof(_heroFont), nameof(_subtitleFont), nameof(_detailFont))]
	private void EnsureWeatherFonts(float scale)
	{
		if (_heroFont == null || _subtitleFont == null || _detailFont == null || _fontScale != scale)
		{
			DisposeWeatherFonts();
			_heroFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal) ?? SKTypeface.Default, 60f * scale)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_subtitleFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.SemiBold) ?? SKTypeface.Default, 15f * scale)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_detailFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Medium) ?? SKTypeface.Default, 13f * scale)
			{
				Subpixel = true,
				Edging = SKFontEdging.Antialias
			};
			_fontScale = scale;
		}
	}

	internal TilePicture? RenderWeatherPicture(WeatherSnapshot weather, float deviceScale, int sizePercent, string inkColor)
	{
		float scale = DatePartFormatter.ClampSize(sizePercent) / 100f;
		EnsureWeatherFonts(scale);
		PlainWeatherLines lines = BuildWeatherLines(weather);
		SKFont temperatureFont = _heroFont!;
		SKFont skyFont = _subtitleFont!;
		SKFont placeFont = _detailFont!;
		string sky = ToUpperText(lines.Sky);
		string place = ToUpperText(lines.Place);
		float skySpacing = 3.5f * scale;
		float placeSpacing = 1.5f * scale;
		float padding = 10f * scale;
		float iconSize = lines.Icon.HasValue ? temperatureFont.Size * 0.62f : 0f;
		float gap = lines.Icon.HasValue && lines.Temperature.Length > 0 ? temperatureFont.Size * 0.2f : 0f;
		float headerWidth = iconSize + gap + MeasureTextWidth(temperatureFont, lines.Temperature);
		float captionWidth = MathF.Max(MeasurePlainWeatherText(skyFont, sky, skySpacing), MeasurePlainWeatherText(placeFont, place, placeSpacing));
		float width = MathF.Max(230f * scale, MathF.Max(headerWidth, captionWidth)) + padding * 2f;
		float temperatureY = padding - temperatureFont.Metrics.Ascent * 0.92f;
		float skyY = temperatureY + temperatureFont.Metrics.Descent * 0.4f + skyFont.Size * 1.6f;
		float placeY = skyY + placeFont.Size * 1.75f;
		float height = placeY + placeFont.Metrics.Descent + padding;
		SKColor ink = ResolveTileInkColor(inkColor);
		return RenderTileToReusableSurface(ref _weatherTileSurface, width, height, deviceScale, canvas =>
		{
			float centerX = width / 2f;
			float temperatureX = centerX - headerWidth / 2f;
			if (lines.Icon is { } icon)
			{
				float iconY = temperatureY - temperatureFont.Metrics.CapHeight * 0.5f;
				IconPainter.DrawCenteredIcon(canvas, icon, temperatureX + iconSize / 2f, iconY, iconSize, ink);
				temperatureX += iconSize + gap;
			}
			_textPaint.Color = ink;
			DrawText(canvas, lines.Temperature, temperatureX, temperatureY, SKTextAlign.Left, temperatureFont, _textPaint);
			DrawPlainWeatherText(canvas, sky, centerX, skyY, skyFont, skySpacing);
			_textPaint.Color = ink.WithAlpha((byte)(ink.Alpha * 0.75f));
			DrawPlainWeatherText(canvas, place, centerX, placeY, placeFont, placeSpacing);
		});
	}

	internal void DrawPlainWeatherWidget(SKCanvas canvas, SKRect rect, float opacity, WeatherSnapshot weather)
	{
		PlainWeatherLines lines = BuildWeatherLines(weather);
		float availableWidth = rect.Width - 24f;
		float baseline = rect.Top + 34f;
		SKColor ink = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		float temperatureX = rect.MidX - MeasureTextWidth(_largeTitleFont, lines.Temperature) / 2f;
		if (lines.Icon is { } icon)
		{
			float gap = lines.Temperature.Length > 0 ? 6f : 0f;
			temperatureX -= (20f + gap) / 2f;
			IconPainter.DrawCenteredIcon(canvas, icon, temperatureX + 10f, baseline - 9f, 20f, ink);
			temperatureX += 20f + gap;
		}
		_textPaint.Color = ink;
		DrawText(canvas, lines.Temperature, temperatureX, baseline, SKTextAlign.Left, _largeTitleFont, _textPaint);
		DrawText(canvas, EllipsizeText(lines.Sky, _captionFont, availableWidth), rect.MidX, baseline + 18f, SKTextAlign.Center, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string detail = lines.Range.Length == 0 || MeasureTextWidth(_captionFont, lines.Place) <= availableWidth ? lines.Place : lines.Range;
		DrawText(canvas, EllipsizeText(detail, _captionFont, availableWidth), rect.MidX, baseline + 33f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private static string ToUpperText(string text) => text.ToUpper(CultureInfo.CurrentCulture);

	private void DrawPlainWeatherText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing)
	{
		if (CanSpaceTextElements(text, font))
			DrawCenteredSpacedText(canvas, text, x, y, font, spacing);
		else
			DrawText(canvas, text, x, y, SKTextAlign.Center, font, _textPaint);
	}

	private float MeasurePlainWeatherText(SKFont font, string text, float spacing) =>
		!CanSpaceTextElements(text, font) ? MeasureTextWidth(font, text) : MeasureSpacedText(font, text, spacing);

	private bool CanSpaceTextElements(string text, SKFont font) =>
		!BidiTextSegmenter.ContainsRightToLeft(text) && CanRenderWithTypeface(text, font);

	internal void DrawWeatherWidget(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, double widgetPanelOpenedAt)
	{
		WeatherIcon weatherIcon = weather.GetIconAt(DateTimeOffset.UtcNow);
		if (WeatherStyleSetting.Style == WeatherStyle.Minimal)
			DrawMinimalWeather(canvas, bounds, opacity, weather, weatherIcon);
		else
			DrawColourfulWeather(canvas, bounds, opacity, weather, weatherIcon, widgetPanelOpenedAt);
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
		string temperatureUnit = weather.Fahrenheit ? "°F" : "°";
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
		string conditionAndPlace = weather.Guessed
			? GetWeatherConditionLabel(icon) + " · " + GlimbarLocalization.TranslateFormat("near {0}", weather.Place)
			: GetWeatherConditionLabel(icon) + " · " + weather.Place;
		DrawText(canvas, MeasureTextWidth(_captionFont, conditionAndPlace) <= conditionWidth ? conditionAndPlace : EllipsizeText(GetWeatherConditionLabel(icon), _captionFont, conditionWidth),
			left, footerBaseline, SKTextAlign.Left, _captionFont, _textPaint);
	}

	internal static GlimbarIcon GetWeatherGlyph(WeatherIcon icon) => icon switch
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

	internal static string GetWeatherStatusMessage(WeatherSnapshot weather)
	{
		string status = weather.Note;
		if (status == "loading")
			return GlimbarLocalization.Translate("Looking outside…");
		if (status == "offline")
			return GlimbarLocalization.Translate("No connection right now");
		if (status == "nolocation")
			return GlimbarLocalization.Translate("Turn on Windows location or pick a city in settings");
		if (status == "notfound")
			return GlimbarLocalization.Translate("Place not found, pick one in settings");
		return GlimbarLocalization.Translate("Set a city in settings");
	}

	private void DrawColourfulWeather(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, WeatherIcon icon, double widgetPanelOpenedAt)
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
		bool animateIcon = !ReduceMotion && _animationClock - widgetPanelOpenedAt < 12.0;
		DrawAnimatedWeatherIcon(canvas, icon, bounds.Left + 26f, bounds.Top + 24f, opacity, !animateIcon);
		if (animateIcon)
			RequestAnimationFrameIfMotionEnabled("DrawColourfulWeather");
		string temperatureUnit = weather.Fahrenheit ? "°F" : "°";
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, $"{Math.Round(weather.Temperature)}{temperatureUnit}", bounds.Left + 50f, bounds.Top + 32f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		string highLowText = GlimbarLocalization.TranslateFormat("H {0}°  L {1}°", Math.Round(weather.High), Math.Round(weather.Low));
		float highLowWidth = MeasureTextWidth(_captionFont, highLowText);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, highLowText, bounds.Right - 12f, bounds.Bottom - 10f, SKTextAlign.Right, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(208f * opacity));
		string conditionAndPlace = weather.Guessed
			? GetWeatherConditionLabel(icon) + " · " + GlimbarLocalization.TranslateFormat("near {0}", weather.Place)
			: GetWeatherConditionLabel(icon) + " · " + weather.Place;
		DrawText(canvas, EllipsizeText(conditionAndPlace, _captionFont, bounds.Width - 24f - highLowWidth - 8f), bounds.Left + 12f, bounds.Bottom - 10f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawAnimatedWeatherIcon(SKCanvas canvas, WeatherIcon icon, float centerX, float centerY, float opacity, bool freezeAnimation)
	{
		float time = freezeAnimation ? 0f : (float)_animationClock;
		bool showSun = icon is WeatherIcon.Sun or WeatherIcon.PartlyCloudy;
		bool offsetCloud = showSun || icon == WeatherIcon.PartlyCloudyNight;
		if (icon == WeatherIcon.PartlyCloudyNight)
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Moon, centerX + 5f, centerY - 5f, 14f, GetForegroundColor().WithAlpha((byte)(240f * opacity)), true);
		if (showSun)
		{
			bool fullSun = icon == WeatherIcon.Sun;
			float sunX = fullSun ? centerX : centerX + 5f;
			float sunY = fullSun ? centerY : centerY - 5f;
			float sunRadius = fullSun ? 7f : 5f;
			SKColor sunColor = new SKColor(byte.MaxValue, 204, 77);
			canvas.DrawCircle(sunX, sunY, sunRadius + 1f,
				GetGlowPaintForColor(4f, IslandPaintColors.NightLightOrange.WithAlpha((byte)(160f * opacity))));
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
				return;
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
		GlimbarIcon cloudIcon = icon == WeatherIcon.Fog ? GlimbarIcon.CloudFog : GlimbarIcon.Cloud;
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

	private static SKColor GetWeatherIconColor(WeatherIcon icon) => icon switch
	{
		WeatherIcon.Sun => new SKColor(byte.MaxValue, 159, 10),
		WeatherIcon.Moon or WeatherIcon.PartlyCloudyNight => new SKColor(94, 92, 230),
		WeatherIcon.PartlyCloudy => new SKColor(byte.MaxValue, 179, 64),
		WeatherIcon.Rain => new SKColor(10, 132, byte.MaxValue),
		WeatherIcon.Snow => new SKColor(159, 231, byte.MaxValue),
		WeatherIcon.Storm => new SKColor(191, 90, 242),
		_ => new SKColor(142, 155, 174),
	};

	private static string GetWeatherConditionLabel(WeatherIcon icon) => icon switch
	{
		WeatherIcon.Sun => GlimbarLocalization.Translate("Sunny"),
		WeatherIcon.Moon => GlimbarLocalization.Translate("Clear"),
		WeatherIcon.PartlyCloudy or WeatherIcon.PartlyCloudyNight => GlimbarLocalization.Translate("Partly cloudy"),
		WeatherIcon.Fog => GlimbarLocalization.Translate("Fog"),
		WeatherIcon.Rain => GlimbarLocalization.Translate("Rain"),
		WeatherIcon.Snow => GlimbarLocalization.Translate("Snow"),
		WeatherIcon.Storm => GlimbarLocalization.Translate("Storm"),
		_ => GlimbarLocalization.Translate("Cloudy"),
	};

	internal void DrawAirQualityTile(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather)
	{
		bool chinaStandard = GlimbarLocalization.CurrentLanguage.Code == "zh-Hans";
		int? displayedAqi = chinaStandard ? weather.ChinaAqi ?? weather.UsAqi : weather.UsAqi ?? weather.ChinaAqi;
		if (displayedAqi is int aqi)
		{
			float left = bounds.Left + 12f;
			float right = bounds.Right - 12f;
			AirBand band = AirQualityBand.Classify(aqi);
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
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Wind, weather.HasData || weather.Note == "loading" ? GlimbarLocalization.Translate("Looking outside…") : GetWeatherStatusMessage(weather), opacity);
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

	internal void DrawSunTimesTile(SKCanvas canvas, SKRect bounds, float opacity, WeatherSnapshot weather, DateTimeOffset now)
	{
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		MoonState moon = MoonPhaseCalculator.Compute(now);
		SKPoint moonCenter = new SKPoint(right - 16f, bounds.Top + 26f);
		DrawMoon(canvas, moonCenter, 13f, moon, opacity);
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawText(canvas, EllipsizeText(GetMoonPhaseName(moon.Name), _captionFont, 92f), right, bounds.Bottom - 10f, SKTextAlign.Right, _captionFont, _textPaint);
		if (weather.Sunrise is DateTime sunrise && weather.Sunset is DateTime sunset)
		{
			DateTimeOffset sunriseAtCity = new DateTimeOffset(sunrise, weather.UtcOffset);
			DateTimeOffset sunsetAtCity = new DateTimeOffset(sunset, weather.UtcOffset);
			DrawSunEventTime(canvas, GlimbarIcon.Sunrise, TimeFormatSetting.FormatTime(sunriseAtCity.ToOffset(now.Offset)), left, bounds.Top + 26f, opacity);
			DrawSunEventTime(canvas, GlimbarIcon.Sunset, TimeFormatSetting.FormatTime(sunsetAtCity.ToOffset(now.Offset)), left, bounds.Top + 50f, opacity);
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
		builder.ArcTo(new SKRect(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius), -90f, waxing ? 180f : -180f, forceMoveTo: false);
		float terminatorRadius = Math.Abs(signedRadius);
		SKRect terminator = new SKRect(center.X - terminatorRadius, center.Y - radius, center.X + terminatorRadius, center.Y + radius);
		bool isCrescent = signedRadius > 0f;
		float sweepAngle = waxing == isCrescent ? -180f : 180f;
		if (terminatorRadius > 0.01f)
			builder.ArcTo(terminator, 90f, sweepAngle, forceMoveTo: false);
		else
			builder.LineTo(northPole);
		builder.Close();
		using SKPath moon = builder.Detach();
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		canvas.DrawPath(moon, _fillPaint);
	}

	private void DisposeWeatherFonts()
	{
		_heroFont?.Dispose();
		_subtitleFont?.Dispose();
		_detailFont?.Dispose();
		_heroFont = _subtitleFont = _detailFont = null;
		_fontScale = -1f;
	}

	private void DisposeWeatherResources(bool releaseSurfaces)
	{
		DisposeWeatherFonts();
		if (!releaseSurfaces)
			return;
		_weatherTileSurface?.Dispose();
		_weatherTileSurface = null;
		_weatherIconGlowShader?.Dispose();
		_weatherIconGlowShader = null;
		_weatherCornerGlowShader?.Dispose();
		_weatherCornerGlowShader = null;
		_moonBuilder?.Dispose();
		_moonBuilder = null;
	}

	internal override void ResetCaches(bool releaseSurfaces) => DisposeWeatherResources(releaseSurfaces);

	internal override void DisposeResources() => DisposeWeatherResources(true);
}
