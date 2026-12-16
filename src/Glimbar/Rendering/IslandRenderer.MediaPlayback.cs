using System;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPaint? _transportPaint;
	private SKPath? _playPauseIcon;
	private SKPathBuilder? _playPauseBuilder;
	private (float X, float Y, float Scale, float Progress) _playPauseKey;
	private SKPaint? _titleFadePaint;
	private (float Left, float Width, byte Alpha) _titleFadeKey;

	private void DrawExpandedMedia(SKCanvas canvas, SKRect bounds, SKRect artworkBounds, float opacity, MediaSnapshot media, DateTimeOffset now)
	{
		SKPoint? pointer = GetPanelPointer();
		DrawMediaSourceBadge(canvas, artworkBounds, opacity);
		RegisterHit(IslandHit.MusicSource, artworkBounds);
		// When revealing from the right, the cover travels through the transport buttons.
		float titleLeft = MathF.Max(bounds.Left + 112f, artworkBounds.Right + 16f);
		float available = GetTransportLeft(bounds) - titleLeft;
		if (available > 0f)
		{
			DrawPlaybackControls(canvas, bounds, media, opacity * MathF.Min(1f, available / 16f), pointer);
			DrawTrackDetails(canvas, bounds, titleLeft, available - 6f, media, opacity);
		}
		DrawMediaTimeline(canvas, bounds, media, now, opacity, pointer);
		DrawMediaVolumeControls(canvas, bounds, media, opacity, pointer);
	}

	private void DrawMediaSourceBadge(SKCanvas canvas, SKRect bounds, float opacity)
	{
		if (_fallbackArtwork == null)
		{
			float scale = (1f - 0.15f * (1f - _playingAmount)) * (bounds.Width / _metrics.ExpandedArtSize);
			float size = 24f * scale;
			SKRect rect = SKRect.Create(bounds.Right + 7f * scale - size, bounds.Bottom + 7f * scale - size, size, size);
			byte alpha = (byte)(255f * opacity);
			_fillPaint.Color = Theme.Pill.WithAlpha((byte)((float)Math.Max((int)Theme.Pill.Alpha, 224) * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(rect, 2.5f, 2.5f), ScaleByPanelFactor(8f * scale + 2.5f), _fillPaint);
			SKImage? sourceIcon = MediaSourceIcon;
			_fillPaint.Color = sourceIcon != null ? new SKColor(38, 38, 42, alpha) : GetMediaAccentColor().WithAlpha(alpha);
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(8f * scale), _fillPaint);
			if (sourceIcon != null)
			{
				canvas.DrawImage(sourceIcon, SKRect.Inflate(rect, -3f * scale, -3f * scale), _mipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
			}
			else
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, rect.MidX, rect.MidY, 14f * scale, GetInvertedForegroundColor().WithAlpha(alpha));
			}
		}
	}

	private void DrawTrackDetails(SKCanvas canvas, SKRect bounds, float left, float width, MediaSnapshot media, float opacity)
	{
		// The title's edge fades need 10 DIP on the left and 12 DIP on the right.
		if (width < 22f) return;
		RegisterHit(IslandHit.MusicSource, SKRect.Create(left, bounds.Top + 42f, width, 42f));
		var (outgoing, offset, fade) = TrackTransition((float)(_animationClock - _trackTransitionStart));
		string title = outgoing ? _displayedTrackTitle : media.Title;
		string artist = outgoing ? _displayedTrackArtist : media.Artist;
		if (title.Length == 0) title = GlimbarLocalization.Translate("Not playing");
		opacity *= Math.Clamp(fade, 0f, 1f);
		_textPaint.Color = GetTrackTitleColor().WithAlpha((byte)(255f * opacity));
		DrawScrollingTrackTitle(canvas, title, left, bounds.Top + 60f + offset, width);
		_textPaint.Color = _albumTextColor.WithAlpha((byte)(_albumTextColor.Alpha * opacity));
		DrawText(canvas, EllipsizeText(artist, _bodyFont, width), left, bounds.Top + 80f + offset, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	internal static (bool Outgoing, float Offset, float Opacity) TrackTransition(float seconds)
	{
		if (seconds is >= 0f and < 0.2f)
		{
			float progress = seconds / 0.2f;
			return (true, -10f * progress * progress, 1f - progress);
		}
		if (seconds is >= 0.2f and < 0.52f)
		{
			float progress = (seconds - 0.2f) / 0.32f;
			return (false, 12f * (1f - EaseOutBack(progress)), progress);
		}
		return (false, 0f, 1f);
	}

	private void DrawScrollingTrackTitle(SKCanvas canvas, string title, float left, float baseline, float maxWidth)
	{
		if (title != _measuredTrackTitle)
		{
			_measuredTrackTitle = title;
			_measuredTrackWidth = MeasureTextWidth(_titleFont, title);
		}
		if (_measuredTrackWidth <= maxWidth || ReduceMotion)
		{
			DrawText(canvas, EllipsizeText(title, _titleFont, maxWidth), left, baseline, SKTextAlign.Left, _titleFont, _textPaint);
			return;
		}
		const float gap = 22f;
		const float pixelsPerSecond = 30f;
		const float pauseSeconds = 3f;
		float scrollSeconds = (_measuredTrackWidth + gap) / pixelsPerSecond;
		float elapsed = (float)(_trackPlaybackSeconds % (pauseSeconds + scrollSeconds));
		float offset = Math.Max(0f, elapsed - pauseSeconds) * pixelsPerSecond;
		var viewport = new SKRect(left, baseline - 20f, left + maxWidth, baseline + 8f);
		canvas.SaveLayer(viewport, null);
		DrawText(canvas, title, left - offset, baseline, SKTextAlign.Left, _titleFont, _textPaint);
		DrawText(canvas, title, left - offset + _measuredTrackWidth + gap, baseline, SKTextAlign.Left, _titleFont, _textPaint);
		float leftFade = Math.Clamp(offset / 10f, 0f, 1f);
		byte alpha = (byte)(255f * (1f - leftFade));
		if (_titleFadePaint == null || _titleFadeKey != (left, maxWidth, alpha))
		{
			using var shader = SKShader.CreateLinearGradient(new SKPoint(left, 0f), new SKPoint(viewport.Right, 0f),
				[SKColors.Black.WithAlpha(alpha), SKColors.Black, SKColors.Black, SKColors.Transparent],
				[0f, 10f / maxWidth, 1f - 12f / maxWidth, 1f], SKShaderTileMode.Clamp);
			_titleFadePaint ??= new SKPaint { BlendMode = SKBlendMode.DstIn };
			_titleFadePaint.Shader = shader;
			_titleFadeKey = (left, maxWidth, alpha);
		}
		canvas.DrawRect(viewport, _titleFadePaint);
		canvas.Restore();
	}

	private static float GetTransportLeft(SKRect bounds)
	{
		return bounds.Right - 18f - 128f;
	}

	private void DrawPlaybackControls(SKCanvas canvas, SKRect bounds, MediaSnapshot media, float opacity, SKPoint? pointer)
	{
		float centerY = bounds.Top + 46f + 24f;
		SKRect previousButton = SKRect.Create(GetTransportLeft(bounds), centerY - 18f, 36f, 36f);
		SKRect playPauseButton = SKRect.Create(previousButton.Right + 4f, centerY - 24f, 48f, 48f);
		SKRect nextButton = SKRect.Create(playPauseButton.Right + 4f, centerY - 18f, 36f, 36f);
		DrawSkipButton(canvas, previousButton, IslandHit.Previous, media.CanSkipPrevious, -1, opacity, pointer);
		DrawSkipButton(canvas, nextButton, IslandHit.Next, media.CanSkipNext, 1, opacity, pointer);
		float hover = GetHitAlpha(IslandHit.PlayPause, IsPointInRect(pointer, playPauseButton));
		float press = GetHitScale(IslandHit.PlayPause, IsPressedHit(IslandHit.PlayPause, pointer, playPauseButton) || GetPressBounce(IslandHit.PlayPause) > 0.3f);
		DrawHoverHighlight(canvas, playPauseButton, 16f, hover, opacity);
		canvas.Save();
		float scale = 1f - 0.12f * press;
		canvas.Scale(scale, scale, playPauseButton.MidX, playPauseButton.MidY);
		DrawPlayPauseMorph(canvas, playPauseButton.MidX, playPauseButton.MidY, 30f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		canvas.Restore();
		RegisterHit(IslandHit.PlayPause, playPauseButton);
	}

	private void DrawSkipButton(SKCanvas canvas, SKRect bounds, IslandHit hit, bool enabled, int direction, float opacity, SKPoint? pointer)
	{
		float hover = (enabled ? GetHitAlpha(hit, IsPointInRect(pointer, bounds)) : GetHitAlpha(hit, false));
		DrawHoverHighlight(canvas, bounds, 12f, hover, opacity);
		float bounce = GetPressBounce(hit) * 7f * (float)direction;
		SKColor color = GetForegroundColor().WithAlpha((byte)((float)(enabled ? 255 : 90) * opacity));
		DrawSkipIcon(canvas, (direction < 0) ? _previousTrackPath.Value : _nextTrackPath.Value, bounds.MidX + bounce, bounds.MidY, 20f, color);
		RegisterHit(hit, bounds);
	}

	private void DrawSkipIcon(SKCanvas canvas, SKPath path, float centerX, float centerY, float size, SKColor color)
	{
		canvas.Save();
		canvas.Translate(centerX - size / 2f, centerY - size / 2f);
		canvas.Scale(size / 24f);
		canvas.DrawPath(path, GetTransportPaint(color, 1.2f));
		canvas.Restore();
	}

	private SKPaint GetTransportPaint(SKColor color, float strokeWidth)
	{
		_transportPaint ??= new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.StrokeAndFill,
			StrokeJoin = SKStrokeJoin.Round
		};
		_transportPaint.Color = color;
		_transportPaint.StrokeWidth = strokeWidth;
		return _transportPaint;
	}

	private void DrawPlayPauseMorph(SKCanvas canvas, float centerX, float centerY, float size, SKColor color)
	{
		float progress = _pausedAmount * _pausedAmount * (3f - 2f * _pausedAmount);
		float scale = size / 24f;
		if (_playPauseIcon == null || _playPauseKey != (centerX, centerY, scale, progress))
		{
			_playPauseBuilder ??= new SKPathBuilder();
			SKPath path = BuildPlayPauseIcon(_playPauseBuilder, centerX, centerY, scale, progress);
			_playPauseIcon?.Dispose();
			_playPauseIcon = path;
			_playPauseKey = (centerX, centerY, scale, progress);
		}
		canvas.DrawPath(_playPauseIcon, GetTransportPaint(color, 1.2f * scale));
	}

	private static SKPath BuildPlayPauseIcon(SKPathBuilder builder, float centerX, float centerY, float scale, float progress)
	{
		builder.Reset();
		for (int part = 0; part < 2; part++)
		{
			for (int pointIndex = 0; pointIndex < 4; pointIndex++)
			{
				SKPoint pause = PauseIconPoints[part][pointIndex];
				SKPoint play = PlayIconPoints[part][pointIndex];
				SKPoint point = new SKPoint(centerX + (pause.X + (play.X - pause.X) * progress - 12f) * scale, centerY + (pause.Y + (play.Y - pause.Y) * progress - 12f) * scale);
				if (pointIndex == 0)
				{
					builder.MoveTo(point);
				}
				else
				{
					builder.LineTo(point);
				}
			}
			builder.Close();
		}
		return builder.Detach();
	}
}
