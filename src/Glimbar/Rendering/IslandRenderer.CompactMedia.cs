using System;
using Glimbar.Core.Common;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private float _visualizerLevel;

	private void DrawCompactMedia(SKCanvas canvas, SKRect bounds, CardPanelController controller, MediaSnapshot media, PanelContent content, double nowSeconds)
	{
		if (IsSideDocked())
		{
			DrawSideCompactMedia(canvas, bounds, controller, media, content, nowSeconds);
			return;
		}
		float opacity = controller.CompactOpacity;
		float right = bounds.Right - _metrics.CompactArtInset - 4f;
		bool timerActive = content.Timer.IsActive();
		if (controller.TitleInPill)
		{
			float indicatorWidth = timerActive ? MeasureCompactTimer(content) : 24f;
			DrawCompactTrackTitle(canvas, bounds, media, opacity, controller.CompactArtworkInset, right - indicatorWidth - 10f);
		}
		if (timerActive)
		{
			DrawCompactTimer(canvas, right, bounds.MidY, opacity, content);
		}
		else
		{
			DrawCompactVisualizer(canvas, right, bounds.MidY, opacity, media.IsPlaying, nowSeconds);
		}
	}

	private float GetVisualizerLevel(int column, double nowSeconds, bool hasSessionMeter)
	{
		if (ReduceMotion) return 0.45f + 0.15f * (column % 2);
		double phase = nowSeconds * (1.6 + column * 0.37) + column * 1.3;
		float swing = 0.5f + 0.5f * (float)(Math.Sin(phase) * Math.Cos(phase * 0.53));
		if (hasSessionMeter)
		{
			if (_visualizerLevel <= 0f) return 0f;
			float columnGain = 0.62f + 0.20f * column;
			return Math.Clamp(_visualizerLevel * columnGain * (0.28f + 0.72f * swing), 0f, 1f);
		}
		// No per-app meter for this source (store apps, some web players):
		// keep a gentle scripted motion instead of a dead indicator.
		return 0.30f + 0.30f * swing;
	}

	// Core Audio's MasterPeakValue is linear amplitude; normal music rarely approaches 1.
	// Compress the low end so a small four-column indicator still shows useful movement.
	private static float ShapeVisualizerPeak(float peak)
	{
		peak = Math.Clamp(peak, 0f, 1f);
		return 1f - MathF.Exp(-4f * peak);
	}

	private float SmoothVisualizerLevel(float current, float target)
	{
		target = Math.Clamp(target, 0f, 1f);
		if (ReduceMotion)
		{
			return target;
		}
		// Keep the attack crisp while shortening the release tail so beats separate clearly.
		float rate = target > current ? 45f : 8f;
		return current + (target - current) * (1f - MathF.Exp(-_frameDeltaSeconds * rate));
	}

	private void DrawCompactVisualizer(SKCanvas canvas, float right, float centerY, float opacity, bool playing, double nowSeconds)
	{
		const int columns = 4;
		_visualizerLevel = SmoothVisualizerLevel(_visualizerLevel, playing ? ShapeVisualizerPeak(MediaLevel) : 0f);
		if (playing && _visualizerLevel > 0.004f)
		{
			RequestAnimationFrameIfMotionEnabled("DrawCompactVisualizer");
		}
		float stride = UseVisualizerBars ? 6f : 5.5f;
		_fillPaint.Color = (UseThemeVisualizerColor ? GetAccentColor() : GetMediaAccentColor()).WithAlpha((byte)(255f * opacity));
		for (int column = 0; column < columns; column++)
		{
			float left = right - (columns - column) * stride;
			float level = playing ? GetVisualizerLevel(column, nowSeconds, MediaMeterAvailable) : 0f;
			if (UseVisualizerBars)
			{
				float halfHeight = (3f + 16f * level) / 2f;
				var bar = new SKRect(left, centerY - halfHeight, left + 3f, centerY + halfHeight);
				canvas.DrawRoundRect(bar, 1.5f, 1.5f, _fillPaint);
				continue;
			}

			int rows = Math.Clamp(1 + (int)MathF.Floor(level * 4f), 1, 4);
			for (int row = 0; row < rows; row++)
			{
				float top = centerY + 8.25f - (row + 1) * 3f - row * 1.5f;
				canvas.DrawRect(SKRect.Create(left, top, 3f, 3f), _fillPaint);
			}
		}
	}

	private void DrawCompactTrackTitle(SKCanvas canvas, SKRect bounds, MediaSnapshot media, float opacity, float artworkInset, float right)
	{
		const float minimumLabelWidth = 36f;
		const float labelGap = 7f;
		float left = bounds.Left + artworkInset + _metrics.CompactArtSize + 8f;
		float availableWidth = right - left;
		if (availableWidth < minimumLabelWidth || media.Title.Length == 0) return;

		SKFontMetrics metrics = _bodyFont.Metrics;
		float baseline = bounds.MidY + TextWidthEstimator.EstimateWidth(media.Title, _bodyFont.Size, metrics.CapHeight, metrics.XHeight);
		string title = EllipsizeText(media.Title, _bodyFont, availableWidth);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, title, left, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
		if (media.Artist.Length == 0 || title != media.Title) return;

		float titleWidth = MeasureTextWidth(_bodyFont, title);
		float artistWidth = availableWidth - titleWidth - labelGap;
		if (artistWidth < minimumLabelWidth) return;
		_textPaint.Color = GetMutedTextColor(140, opacity);
		DrawText(canvas, EllipsizeText(media.Artist, _bodyFont, artistWidth), left + titleWidth + labelGap, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawSideCompactMedia(SKCanvas canvas, SKRect bounds, CardPanelController controller, MediaSnapshot media, PanelContent content, double nowSeconds)
	{
		float opacity = controller.CompactOpacity;
		float midX = bounds.MidX;
		float indicatorY = bounds.Bottom - bounds.Width / 2f - 4f;
		if (content.Timer.IsActive())
		{
			DrawStackedStatusValue(canvas, bounds, FocusTimer.FormatDuration(content.Timer.GetRemaining(content.TimerNow)), opacity);
			DrawCircularTimerProgress(canvas, midX, indicatorY, 8f, content.Timer.GetProgress(content.TimerNow), opacity, content.Timer.Phase == TimerPhase.Break);
			return;
		}
		var track = new SKRect(midX - 1f, bounds.Top + bounds.Width + 6f, midX + 1f, indicatorY - 22f);
		if (media.Timeline.HasDuration && track.Height > 8f)
		{
			_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
			canvas.DrawRoundRect(track, 1f, 1f, _fillPaint);
			float progress = (float)media.Timeline.GetProgress(DateTimeOffset.Now);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(208f * opacity));
			track.Bottom = track.Top + track.Height * progress;
			canvas.DrawRoundRect(track, 1f, 1f, _fillPaint);
		}
		canvas.Save();
		canvas.RotateDegrees(Side == IslandSide.Right ? -90f : 90f, midX, indicatorY);
		DrawCompactVisualizer(canvas, midX + 11f, indicatorY, opacity, media.IsPlaying, nowSeconds);
		canvas.Restore();
	}
}
