using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class ClockWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private SKSurface? _analogClockSurface;

	internal TilePicture? RenderAnalogClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor)
	{
		float sizeScale = (float)DatePartFormatter.ClampSize(sizePercent) / 100f;
		float sideLength = 186f * sizeScale;
		SKColor ink = ResolveTileInkColor(inkColor);
		return RenderTileToReusableSurface(ref _analogClockSurface, sideLength, sideLength, deviceScale, (SKCanvas canvas) =>
		{
			DrawAnalogClock(canvas, new SKPoint(sideLength / 2f, sideLength / 2f), 85f * sizeScale, now, ink);
		});
	}

	private void DrawAnalogClock(SKCanvas canvas, SKPoint center, float radius, DateTimeOffset time, SKColor color)
	{
		var (hourAngle, minuteAngle) = global::Glimbar.Core.Formatting.ClockDigits.GetHandAngles(time);
		_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
		for (int tick = 0; tick < 12; tick++)
		{
			bool majorTick = tick % 3 == 0;
			_hairlineStrokePaint.Color = color.WithAlpha((byte)((float)(int)color.Alpha * (majorTick ? 1f : 0.55f)));
			_hairlineStrokePaint.StrokeWidth = radius * (majorTick ? 0.035f : 0.022f);
			DrawClockHand(canvas, center, (float)tick * 30f, radius * (majorTick ? 0.8f : 0.86f), radius * 0.96f);
		}
		_hairlineStrokePaint.Color = color;
		_hairlineStrokePaint.StrokeWidth = radius * 0.06f;
		DrawClockHand(canvas, center, hourAngle, (0f - radius) * 0.1f, radius * 0.5f);
		_hairlineStrokePaint.StrokeWidth = radius * 0.035f;
		DrawClockHand(canvas, center, minuteAngle, (0f - radius) * 0.1f, radius * 0.78f);
		_fillPaint.Color = color;
		canvas.DrawCircle(center, radius * 0.055f, _fillPaint);
	}

	private void DrawClockHand(SKCanvas canvas, SKPoint center, float angleDegrees, float startRadius, float endRadius)
	{
		float radians = angleDegrees * MathF.PI / 180f;
		float directionX = MathF.Sin(radians);
		float directionY = 0f - MathF.Cos(radians);
		canvas.DrawLine(center.X + directionX * startRadius, center.Y + directionY * startRadius, center.X + directionX * endRadius, center.Y + directionY * endRadius, _hairlineStrokePaint);
	}

	internal void DrawAnalogWidget(SKCanvas canvas, SKRect bounds, float opacity, DateTimeOffset now)
	{
		float radius = MathF.Min(bounds.Height / 2f - 9f, bounds.Width / 4f);
		SKPoint center = new SKPoint(bounds.Left + 12f + radius, bounds.MidY);
		DrawAnalogClock(canvas, center, radius, now, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		float textLeft = center.X + radius + 14f;
		float textWidth = bounds.Right - 12f - textLeft;
		if (!(textWidth < 30f))
		{
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, EllipsizeText(now.ToString("dddd", CultureInfo.CurrentCulture), _bodyFont, textWidth), textLeft, bounds.MidY - 2f, SKTextAlign.Left, _bodyFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(now.ToString("M", CultureInfo.CurrentCulture), _captionFont, textWidth), textLeft, bounds.MidY + 14f, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	internal void DrawWorldWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras, DateTimeOffset now)
	{
		byte alpha = (byte)(255f * opacity);
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		var (localTime, timeSuffix) = global::Glimbar.Core.Formatting.TimeFormatSetting.SplitTime(now);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, localTime, left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		if (timeSuffix.Length > 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, timeSuffix, left + MeasureTextWidth(_largeTitleFont, localTime) + 4f, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		_textPaint.Color = GetAccentColor().WithAlpha(alpha);
		DrawText(canvas, now.ToString("ddd").ToUpperInvariant(), right, bounds.Top + 19f, SKTextAlign.Right, _captionFont, _textPaint);
		ClockCity city = extras.City ?? TimeZoneCatalog.GetDefaultCity(now.Offset);
		DateTimeOffset cityTime = TimeZoneCatalog.ConvertToCityTime(city, now);
		float baseline = bounds.Bottom - 14f;
		string cityTimeLabel = global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(cityTime);
		string differenceLabel = FormatCityTimeDifference(cityTime.Offset - now.Offset, cityTime.Date.CompareTo(now.Date));
		float timeWidth = MeasureTextWidth(_captionFont, cityTimeLabel);
		float differenceWidth = MeasureTextWidth(_captionFont, differenceLabel) + 8f;
		bool showDifference = right - (left + 16f) - timeWidth - differenceWidth >= 56f;
		float timeRight = (showDifference ? (right - differenceWidth) : right);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Globe, left + 5f, baseline - 4f, 11f, GetMutedTextColor(176, opacity));
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate(city.City), _captionFont, timeRight - timeWidth - 6f - (left + 16f)), left + 16f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, cityTimeLabel, timeRight, baseline, SKTextAlign.Right, _captionFont, _textPaint);
		if (showDifference)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, differenceLabel, right, baseline, SKTextAlign.Right, _captionFont, _textPaint);
		}
	}

	private static string FormatCityTimeDifference(TimeSpan duration, int dayOffset)
	{
		if (dayOffset > 0)
		{
			return GlimbarLocalization.Translate("tomorrow");
		}
		if (dayOffset < 0)
		{
			return GlimbarLocalization.Translate("yesterday");
		}
		if (duration == TimeSpan.Zero)
		{
			return GlimbarLocalization.Translate("same time");
		}
		string sign = ((duration < TimeSpan.Zero) ? "-" : "+");
		TimeSpan absoluteOffset = duration.Duration();
		if (absoluteOffset.Minutes != 0)
		{
			return $"{sign}{(int)absoluteOffset.TotalHours}h {absoluteOffset.Minutes}m";
		}
		return $"{sign}{(int)absoluteOffset.TotalHours}h";
	}

	internal void DrawMultiCityWidget(SKCanvas canvas, SKRect bounds, float opacity, IReadOnlyList<ClockCity> cities,
		DateTimeOffset now, bool fullWidgetGrid)
	{
		byte alpha = (byte)(255f * opacity);
		// In a full island grid the reminder dial overlaps the inner corners of the tiles.
		float inset = !_renderingWidget && fullWidgetGrid && cities.Count >= 3 ? 20f : 12f;
		float left = bounds.Left + inset;
		float right = bounds.Right - inset;
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(now), left, bounds.Top + 20f, SKTextAlign.Left, _titleFont, _textPaint);
		_textPaint.Color = GetAccentColor().WithAlpha(alpha);
		DrawText(canvas, now.ToString("ddd").ToUpper(CultureInfo.CurrentCulture), right, bounds.Top + 20f, SKTextAlign.Right, _captionFont, _textPaint);
		int cityCount = Math.Min(3, cities.Count);
		for (int index = 0; index < cityCount; index++)
		{
			DateTimeOffset cityTime = TimeZoneCatalog.ConvertToCityTime(cities[index], now);
			float baseline = bounds.Top + 38f + (float)index * 14.5f;
			string timeLabel = global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(cityTime);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, timeLabel, right, baseline, SKTextAlign.Right, _captionFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(176, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate(cities[index].City), _captionFont, right - MeasureTextWidth(_captionFont, timeLabel) - 8f - left), left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private void DisposeSurface()
	{
		_analogClockSurface?.Dispose();
		_analogClockSurface = null;
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		if (releaseSurfaces)
			DisposeSurface();
	}

	internal override void DisposeResources() => DisposeSurface();
}
