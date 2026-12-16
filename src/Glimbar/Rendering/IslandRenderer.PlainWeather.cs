using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static PlainWeatherLines BuildWeatherLines(WeatherSnapshot weather)
	{
		if (!weather.HasData)
		{
			return new PlainWeatherLines("", GetWeatherStatusMessage(weather), "", "", GlimbarIcon.CloudSun);
		}
		WeatherIcon icon = weather.GetIconAt(DateTimeOffset.UtcNow);
		string unit = (weather.Fahrenheit ? "°F" : "°");
		string place = (weather.Guessed ? GlimbarLocalization.TranslateFormat("near {0}", weather.Place) : weather.Place);
		string range = GlimbarLocalization.TranslateFormat("H {0}°  L {1}°", Math.Round(weather.High), Math.Round(weather.Low));
		return new PlainWeatherLines($"{Math.Round(weather.Temperature)}{unit}", GetWeatherConditionLabel(icon), (place.Length > 0) ? (place + "  ·  " + range) : range, range, GetWeatherGlyph(icon));
	}

	public static string GetWeatherPictureKey(WeatherSnapshot weather)
	{
		return BuildWeatherLines(weather).ToString();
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

	public TilePicture? RenderWeatherPicture(WeatherSnapshot weather, float deviceScale, int sizePercent, string inkColor)
	{
		float scale = DatePartFormatter.ClampSize(sizePercent) / 100f;
		EnsureWeatherFonts(scale);
		PlainWeatherLines lines = BuildWeatherLines(weather);
		SKFont temperatureFont = _heroFont;
		SKFont skyFont = _subtitleFont;
		SKFont placeFont = _detailFont;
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

	private void DrawPlainWeatherWidget(SKCanvas canvas, SKRect rect, float opacity, WeatherSnapshot weather)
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
		string detail = ((lines.Range.Length == 0 || MeasureTextWidth(_captionFont, lines.Place) <= availableWidth) ? lines.Place : lines.Range);
		DrawText(canvas, EllipsizeText(detail, _captionFont, availableWidth), rect.MidX, baseline + 33f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private static string ToUpperText(string text)
	{
		return text.ToUpper(CultureInfo.CurrentCulture);
	}

	private void DrawPlainWeatherText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing)
	{
		if (CanSpaceTextElements(text, font))
		{
			DrawCenteredSpacedText(canvas, text, x, y, font, spacing);
		}
		else
		{
			DrawText(canvas, text, x, y, SKTextAlign.Center, font, _textPaint);
		}
	}

	private float MeasurePlainWeatherText(SKFont font, string text, float spacing)
	{
		if (!CanSpaceTextElements(text, font))
		{
			return MeasureTextWidth(font, text);
		}
		return MeasureSpacedText(font, text, spacing);
	}

	private bool CanSpaceTextElements(string text, SKFont font) =>
		!BidiTextSegmenter.ContainsRightToLeft(text) && CanRenderWithTypeface(text, font);

	private void DisposeWeatherFonts()
	{
		_heroFont?.Dispose();
		_subtitleFont?.Dispose();
		_detailFont?.Dispose();
		_heroFont = (_subtitleFont = (_detailFont = null));
		_fontScale = -1f;
	}
}
