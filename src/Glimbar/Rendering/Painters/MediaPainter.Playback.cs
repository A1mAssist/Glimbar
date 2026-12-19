using System;
using Glimbar.Core.Media;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class MediaPainter
{
	private string _measuredTrackTitle = "";
	private float _measuredTrackWidth;
	private readonly Lazy<SKPath> _previousTrackPath = new Lazy<SKPath>(() => SKPath.ParseSvgPathData("M11 12 20 5.5v13zM2.5 12 11 5.5v13z"));
	private readonly Lazy<SKPath> _nextTrackPath = new Lazy<SKPath>(() => SKPath.ParseSvgPathData("M13 12 4 5.5v13zM21.5 12 13 5.5v13z"));
	private static readonly SKPoint[][] PauseIconPoints = new SKPoint[2][]
	{
		new SKPoint[4]
		{
			new SKPoint(6f, 4.5f),
			new SKPoint(10.5f, 4.5f),
			new SKPoint(10.5f, 19.5f),
			new SKPoint(6f, 19.5f)
		},
		new SKPoint[4]
		{
			new SKPoint(13.5f, 4.5f),
			new SKPoint(18f, 4.5f),
			new SKPoint(18f, 19.5f),
			new SKPoint(13.5f, 19.5f)
		}
	};
	private static readonly SKPoint[][] PlayIconPoints = new SKPoint[2][]
	{
		new SKPoint[4]
		{
			new SKPoint(6.5f, 3.8f),
			new SKPoint(13f, 7.9f),
			new SKPoint(13f, 16.1f),
			new SKPoint(6.5f, 20.2f)
		},
		new SKPoint[4]
		{
			new SKPoint(13f, 7.9f),
			new SKPoint(20f, 12f),
			new SKPoint(20f, 12f),
			new SKPoint(13f, 16.1f)
		}
	};
	private SKPaint? _transportPaint;
	private SKPath? _playPauseIcon;
	private SKPathBuilder? _playPauseBuilder;
	private (float X, float Y, float Scale, float Progress) _playPauseKey;
	private SKPaint? _titleFadePaint;
	private SKShader? _titleFadeShader;
	private (float Left, float Width, byte Alpha, SKColor Color) _titleFadeKey;
	private SKImage? _mediaBadgeSnapshot;
	private SKRectI _mediaBadgeSnapshotBounds;
	private (SKRect Bounds, float Scale, SKColor Pill, SKColor Inner, SKColor Icon,
		SKImage? SourceIcon, SKMatrix Matrix)? _mediaBadgeSnapshotKey;
	private (SKRect Bounds, float Scale, SKColor Pill, SKColor Inner, SKColor Icon,
		SKImage? SourceIcon, SKMatrix Matrix)? _mediaBadgePendingKey;
	private SKImage? _transportSnapshot;
	private SKRectI _transportSnapshotBounds;
	private (SKRect Bounds, SKColor Foreground, float Paused, bool CanPrevious, bool CanNext,
		SKMatrix Matrix)? _transportSnapshotKey;
	private (SKRect Bounds, SKColor Foreground, float Paused, bool CanPrevious, bool CanNext,
		SKMatrix Matrix)? _transportPendingKey;
	private readonly record struct ExpandedMediaChromeKey(
		float BoundsWidth, float BoundsHeight, float TitleLeft, float Width, string Title, string Artist,
		bool IncludeTitle, SKColor Foreground, SKColor Contrast, SKColor Accent, SKColor MediaAccent,
		SKColor AlbumText, SKColor Pill, bool LightSurface, float CornerRoundness, float PlayingAmount,
		float PausedAmount, bool CanSkipPrevious, bool CanSkipNext, MusicVolume Volume, bool ShowLyrics,
		bool IsLyricsDrawerOpen, bool ReduceMotion, float Scale);
	private SKImage? _expandedMediaChromeSnapshot;
	private SKRect _expandedMediaChromeSnapshotDestination;
	private ExpandedMediaChromeKey? _expandedMediaChromeSnapshotKey;
	private ExpandedMediaChromeKey? _expandedMediaChromePendingKey;
	private readonly record struct ExpandedMediaControlsKey(
		float BoundsWidth, float BoundsHeight, SKColor Foreground, SKColor Contrast, SKColor Accent, float PlayingAmount,
		float PausedAmount, bool CanSkipPrevious, bool CanSkipNext, MusicVolume Volume, bool ShowLyrics,
		bool IsLyricsDrawerOpen, bool ReduceMotion, float CornerRoundness, bool LightSurface, float Scale);
	private SKImage? _expandedMediaControlsSnapshot;
	private SKRect _expandedMediaControlsSnapshotDestination;
	private ExpandedMediaControlsKey? _expandedMediaControlsSnapshotKey;
	private ExpandedMediaControlsKey? _expandedMediaControlsPendingKey;

	internal string MeasuredTrackTitle
	{
		get => _measuredTrackTitle;
		set => _measuredTrackTitle = value;
	}

	internal float MeasuredTrackWidth
	{
		get => _measuredTrackWidth;
		set => _measuredTrackWidth = value;
	}

	internal void DrawExpandedMedia(SKCanvas canvas, SKRect bounds, SKRect artworkBounds, float opacity, MediaSnapshot media, DateTimeOffset now)
	{
		MusicVolume musicVolume = MusicVolume;
		bool snapGlyph = ReduceMotion || _renderingWidget || !_volumeGlyphInitialized;
		_volumeGlyph.Advance(_frameDeltaSeconds, Math.Clamp(musicVolume.Level, 0f, 1f), musicVolume.Muted, snapGlyph);
		_volumeGlyphInitialized = true;
		if (_volumeGlyph.IsAnimating)
		{
			RequestAnimationFrameIfMotionEnabled("DrawMusicVolumeGlyph");
		}
		SKPoint? pointer = GetPanelPointer();
		RegisterHit(IslandHit.MusicSource, artworkBounds);
		// When revealing from the right, the cover travels through the transport buttons.
		float titleLeft = bounds.Left + ExpandedMediaTitleLeft;
		float available = bounds.Width - 146f - ExpandedMediaTitleLeft;
		DrawMediaSourceBadge(canvas, artworkBounds, opacity);
		if (available > 0f && TryDrawExpandedMediaChrome(canvas, bounds, opacity, titleLeft, available - 6f, media, pointer))
		{
			DrawMediaTimeline(canvas, bounds, media, now, opacity, pointer);
			RegisterExpandedMediaVolumeHits(bounds, media);
			return;
		}
		bool cachedControls = available >= 16f && TryDrawExpandedMediaControlsSnapshot(canvas, bounds, media, opacity, pointer);
		if (available > 0f)
		{
			if (!cachedControls)
				DrawPlaybackControls(canvas, bounds, media, opacity * MathF.Min(1f, available / 16f), pointer);
			DrawTrackDetails(canvas, bounds, titleLeft, available - 6f, media, opacity);
		}
		DrawMediaTimeline(canvas, bounds, media, now, opacity, pointer);
		if (cachedControls)
			RegisterExpandedMediaVolumeHits(bounds, media);
		else
			DrawMediaVolumeControls(canvas, bounds, media, opacity, pointer);
	}

	private float ExpandedMediaTitleLeft =>
		MathF.Max(112f, _metrics.ExpandedArtInset + _metrics.ExpandedArtSize + 16f);

	private void DrawMediaSourceBadge(SKCanvas canvas, SKRect bounds, float opacity)
	{
		if (_fallbackArtwork == null)
		{
			float scale = GetMediaSourceBadgeScale(bounds);
			SKRect rect = GetMediaSourceBadgeRect(bounds, scale);
			byte alpha = (byte)(255f * opacity);
			SKColor innerColor = MediaSourceIcon != null
				? new SKColor(38, 38, 42, alpha)
				: GetMediaAccentColor().WithAlpha(alpha);
			SKColor iconColor = MediaSourceIcon != null
				? SKColors.White.WithAlpha(alpha)
				: GetInvertedForegroundColor().WithAlpha(alpha);
			if (opacity >= 0.999f && TryDrawMediaBadgeSnapshot(canvas, rect, scale, opacity, innerColor, iconColor))
			{
				return;
			}
			DrawMediaSourceBadgeDirect(canvas, rect, scale, opacity);
		}
	}

	private float GetMediaSourceBadgeScale(SKRect bounds) =>
		(1f - 0.15f * (1f - _playingAmount)) * (bounds.Width / _metrics.ExpandedArtSize);

	private static SKRect GetMediaSourceBadgeRect(SKRect bounds, float scale)
	{
		float size = 24f * scale;
		return SKRect.Create(bounds.Right + 7f * scale - size, bounds.Bottom + 7f * scale - size, size, size);
	}

	private void DrawMediaSourceBadgeDirect(SKCanvas canvas, SKRect rect, float scale, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		SKColor innerColor = MediaSourceIcon != null ? new SKColor(38, 38, 42, alpha) : GetMediaAccentColor().WithAlpha(alpha);
		SKColor iconColor = MediaSourceIcon != null ? SKColors.White.WithAlpha(alpha) : GetInvertedForegroundColor().WithAlpha(alpha);
		_fillPaint.Color = Theme.Pill.WithAlpha((byte)((float)Math.Max((int)Theme.Pill.Alpha, 224) * opacity));
		DrawRoundRect(canvas, SKRect.Inflate(rect, 2.5f, 2.5f), ScaleByPanelFactor(8f * scale + 2.5f), _fillPaint);
		SKImage? sourceIcon = MediaSourceIcon;
		_fillPaint.Color = innerColor;
		DrawRoundRect(canvas, rect, ScaleByPanelFactor(8f * scale), _fillPaint);
		if (sourceIcon != null)
		{
			canvas.DrawImage(sourceIcon, SKRect.Inflate(rect, -3f * scale, -3f * scale), MipmapSampling,
				GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
		}
		else
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, rect.MidX, rect.MidY, 14f * scale, GetInvertedForegroundColor().WithAlpha(alpha));
		}
	}

	private bool TryDrawMediaBadgeSnapshot(SKCanvas canvas, SKRect rect, float scale, float opacity,
		SKColor innerColor, SKColor iconColor)
	{
		if (canvas.Context != null)
		{
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		var key = (rect, scale, Theme.Pill, innerColor, iconColor, MediaSourceIcon, matrix);
		if (_mediaBadgeSnapshot != null && _mediaBadgeSnapshotKey == key)
		{
			DrawMediaBadgeSnapshot(canvas);
			return true;
		}
		if (_mediaBadgeSnapshot != null)
		{
			_mediaBadgeSnapshot.Dispose();
			_mediaBadgeSnapshot = null;
			_mediaBadgeSnapshotKey = null;
		}
		if (_mediaBadgePendingKey != key)
		{
			_mediaBadgePendingKey = key;
			return false;
		}
		SKRect outer = SKRect.Inflate(rect, 2.5f, 2.5f);
		SKRect device = matrix.MapRect(outer);
		int left = (int)MathF.Floor(device.Left);
		int top = (int)MathF.Floor(device.Top);
		int right = (int)MathF.Ceiling(device.Right);
		int bottom = (int)MathF.Ceiling(device.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 256 || height > 256 || (long)width * height > 65_536)
		{
			_mediaBadgePendingKey = null;
			return false;
		}
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Translate(-left, -top);
		target.Concat(matrix);
		_fillPaint.Color = Theme.Pill.WithAlpha((byte)((float)Math.Max((int)Theme.Pill.Alpha, 224) * opacity));
		DrawRoundRect(target, outer, ScaleByPanelFactor(8f * scale + 2.5f), _fillPaint);
		_fillPaint.Color = innerColor;
		DrawRoundRect(target, rect, ScaleByPanelFactor(8f * scale), _fillPaint);
		SKImage? sourceIcon = MediaSourceIcon;
		if (sourceIcon != null)
		{
			target.DrawImage(sourceIcon, SKRect.Inflate(rect, -3f * scale, -3f * scale), MipmapSampling,
				GetSolidPaintForColor(iconColor));
		}
		else
		{
			IconPainter.DrawCenteredIcon(target, GlimbarIcon.Music, rect.MidX, rect.MidY, 14f * scale, iconColor);
		}
		SKImage? image = surface.Snapshot();
		if (image == null)
		{
			return false;
		}
		_mediaBadgeSnapshot = image;
		_mediaBadgeSnapshotBounds = new SKRectI(left, top, right, bottom);
		_mediaBadgeSnapshotKey = key;
		_mediaBadgePendingKey = null;
		DrawMediaBadgeSnapshot(canvas);
		return true;
	}

	private void DrawMediaBadgeSnapshot(SKCanvas canvas)
	{
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_mediaBadgeSnapshot!, _mediaBadgeSnapshotBounds.Left, _mediaBadgeSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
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
		if (title != _measuredTrackTitle)
		{
			_measuredTrackTitle = title;
			_measuredTrackWidth = MeasureTextWidth(_titleFont, title);
		}
		SKColor titleColor = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		SKColor artistColor = _albumTextColor.WithAlpha((byte)(_albumTextColor.Alpha * opacity));
		_textPaint.Color = titleColor;
		DrawScrollingTrackTitle(canvas, title, left, bounds.Top + 60f + offset, width);
		_textPaint.Color = artistColor;
		DrawText(canvas, EllipsizeText(artist, _bodyFont, width), left, bounds.Top + 80f + offset, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawTrackTextContents(SKCanvas canvas, float boundsTop, float left, float width,
		string title, string artist, SKColor titleColor, SKColor artistColor, bool includeTitle)
	{
		if (includeTitle)
		{
			_textPaint.Color = titleColor;
			DrawText(canvas, EllipsizeText(title, _titleFont, width), left, boundsTop + 60f,
				SKTextAlign.Left, _titleFont, _textPaint);
		}
		_textPaint.Color = artistColor;
		DrawText(canvas, EllipsizeText(artist, _bodyFont, width), left, boundsTop + 80f,
			SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private bool IsExpandedMediaChromeStatic(SKRect bounds, MediaSnapshot media, SKPoint? pointer)
	{
		if (_volumeGlyph.IsAnimating)
			return false;
		float playingTarget = media.IsPlaying ? 1f : 0f;
		float pausedTarget = media.IsPlaying ? 0f : 1f;
		if (IsAnimationPending(_playingAmount, playingTarget) ||
			IsAnimationPending(_pausedAmount, pausedTarget))
			return false;
		float transportCenterY = bounds.Top + 70f;
		SKRect previousButton = SKRect.Create(GetTransportLeft(bounds), transportCenterY - 18f, 36f, 36f);
		SKRect playPauseButton = SKRect.Create(previousButton.Right + 4f, transportCenterY - 24f, 48f, 48f);
		SKRect nextButton = SKRect.Create(playPauseButton.Right + 4f, transportCenterY - 18f, 36f, 36f);
		if (IsPointInRect(pointer, previousButton) || IsPointInRect(pointer, playPauseButton) ||
			IsPointInRect(pointer, nextButton) ||
			!Context.IsHitAnimationIdle(IslandHit.Previous) || !Context.IsHitAnimationIdle(IslandHit.PlayPause) ||
			!Context.IsHitAnimationIdle(IslandHit.Next))
			return false;
		MusicVolume volume = MusicVolume;
		bool showLyrics = media.HasSession && (HasLyrics || IsLyricsDrawerOpen);
		float width = (showLyrics ? 24f + (volume.Available ? 10f : 0f) : 0f) + (volume.Available ? 108f : 0f);
		if (width > 0f)
		{
			float centerY = bounds.Top + 149f;
			float left = bounds.MidX - width / 2f;
			if (showLyrics)
			{
				SKRect lyricsButton = SKRect.Create(left, centerY - 11f, 24f, 22f);
				if (IsPointInRect(pointer, lyricsButton) || !Context.IsHitAnimationIdle(IslandHit.Lyrics))
					return false;
				left = lyricsButton.Right + 10f;
			}
			if (volume.Available)
			{
				SKRect muteButton = SKRect.Create(left, centerY - 9f, 18f, 18f);
				SKRect slider = new SKRect(left + 24f, centerY - 7f, left + 108f, centerY + 7f);
				SKRect sliderHit = new SKRect(slider.Left - 7f, centerY - 9f, slider.Right + 7f, centerY + 9f);
				if (IsPointInRect(pointer, SKRect.Inflate(muteButton, 3f, 2f)) ||
					IsPointInRect(pointer, sliderHit) ||
					!Context.IsHitAnimationIdle(IslandHit.MusicMute) || !Context.IsHitAnimationIdle(IslandHit.MusicVolume) ||
					PressedHit.Kind == IslandHit.MusicVolume || volume.ShownUntil > _animationClock)
					return false;
			}
		}
		return true;
	}

	private bool TryDrawExpandedMediaChrome(SKCanvas canvas, SKRect bounds, float opacity,
		float titleLeft, float width, MediaSnapshot media, SKPoint? pointer)
	{
		if (opacity <= 0.001f || width < 22f)
			return false;
		var (outgoing, offset, fade) = TrackTransition((float)(_animationClock - _trackTransitionStart));
		if (outgoing || offset != 0f || fade < 0.999999f || !IsExpandedMediaChromeStatic(bounds, media, pointer))
			return false;
		string title = media.Title;
		string artist = media.Artist;
		if (title.Length == 0) title = GlimbarLocalization.Translate("Not playing");
		if (title != _measuredTrackTitle)
		{
			_measuredTrackTitle = title;
			_measuredTrackWidth = MeasureTextWidth(_titleFont, title);
		}
		bool includeTitle = _measuredTrackWidth <= width || ReduceMotion;
		SKColor foreground = GetForegroundColor();
		float localTitleLeft = ExpandedMediaTitleLeft;
		var key = new ExpandedMediaChromeKey(SnapshotCoordinate(bounds.Width), SnapshotCoordinate(bounds.Height),
			SnapshotCoordinate(localTitleLeft), SnapshotCoordinate(width), title, artist, includeTitle,
			foreground, GetContrastColor(), GetAccentColor(), GetMediaAccentColor(), _albumTextColor, Theme.Pill,
			_lightSurface, _cornerRoundness, _playingAmount, _pausedAmount, media.CanSkipPrevious, media.CanSkipNext,
			MusicVolume, media.HasSession && (HasLyrics || IsLyricsDrawerOpen), IsLyricsDrawerOpen, ReduceMotion,
			MathF.Max(1f, RenderScale));
		if (_expandedMediaChromeSnapshot == null || _expandedMediaChromeSnapshotKey != key)
		{
			_expandedMediaChromeSnapshot?.Dispose();
			_expandedMediaChromeSnapshot = null;
			_expandedMediaChromeSnapshotKey = null;
			if (_expandedMediaChromePendingKey != key)
			{
				_expandedMediaChromePendingKey = key;
				return false;
			}
			if (!BuildExpandedMediaChromeSnapshot(canvas, bounds, media, key, title, artist, localTitleLeft, width, includeTitle))
			{
				_expandedMediaChromePendingKey = null;
				return false;
			}
		}
		DrawExpandedMediaChromeSnapshot(canvas, bounds, opacity);
		if (!includeTitle)
		{
			_textPaint.Color = foreground;
			DrawScrollingTrackTitle(canvas, title, titleLeft, bounds.Top + 60f, width);
		}
		RegisterExpandedMediaTransportHits(bounds);
		RegisterHit(IslandHit.MusicSource, SKRect.Create(titleLeft, bounds.Top + 42f, width, 42f));
		return true;
	}

	private bool BuildExpandedMediaChromeSnapshot(SKCanvas canvas, SKRect bounds, MediaSnapshot media,
		ExpandedMediaChromeKey key, string title, string artist, float titleLeft, float width, bool includeTitle)
	{
		float scale = key.Scale;
		SKRect local = SKRect.Inflate(new SKRect(0f, 0f, bounds.Width, bounds.Height), 12f, 12f);
		int left = (int)MathF.Floor(local.Left * scale);
		int top = (int)MathF.Floor(local.Top * scale);
		int right = (int)MathF.Ceiling(local.Right * scale);
		int bottom = (int)MathF.Ceiling(local.Bottom * scale);
		int snapshotWidth = right - left;
		int snapshotHeight = bottom - top;
		if (snapshotWidth <= 0 || snapshotHeight <= 0 || snapshotWidth > 4096 || snapshotHeight > 2048 ||
			(long)snapshotWidth * snapshotHeight > 1_000_000)
		{
			return false;
		}
		SKImageInfo info = new(snapshotWidth, snapshotHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKSurfaceProperties properties = new(SKPixelGeometry.Unknown);
		using SKSurface? surface = canvas.Context is { IsAbandoned: false } context
			? SKSurface.Create(context, budgeted: true, info, properties)
			: SKSurface.Create(info);
		if (surface == null)
		{
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Scale(scale);
		target.Translate(-left / scale, -top / scale);
		SKRect localBounds = new(0f, 0f, bounds.Width, bounds.Height);
		DrawTransportControlsStatic(target, localBounds, media, 1f);
		DrawTrackTextContents(target, 0f, titleLeft, width, title, artist,
			key.Foreground, key.AlbumText, includeTitle);
		DrawMediaVolumeControlsStatic(target, localBounds, media, 1f);
		SKImage? image = surface.Snapshot();
		if (image == null)
		{
			return false;
		}
		_expandedMediaChromeSnapshot = image;
		_expandedMediaChromeSnapshotDestination = new SKRect(left / scale, top / scale, right / scale, bottom / scale);
		_expandedMediaChromeSnapshotKey = key;
		_expandedMediaChromePendingKey = null;
		return true;
	}

	private void DrawExpandedMediaChromeSnapshot(SKCanvas canvas, SKRect bounds, float opacity)
	{
		byte alpha = (byte)Math.Clamp((int)MathF.Round(255f * opacity), 0, 255);
		SKRect destination = _expandedMediaChromeSnapshotDestination;
		destination.Offset(bounds.Left, bounds.Top);
		canvas.DrawImage(_expandedMediaChromeSnapshot!, destination, SnapshotDrawSampling(canvas),
			GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
	}

	private bool TryDrawExpandedMediaControlsSnapshot(SKCanvas canvas, SKRect bounds, MediaSnapshot media,
		float opacity, SKPoint? pointer)
	{
		if (opacity <= 0.001f || !IsExpandedMediaChromeStatic(bounds, media, pointer))
			return false;
		bool showLyrics = media.HasSession && (HasLyrics || IsLyricsDrawerOpen);
		float scale = MathF.Max(1f, RenderScale);
		var key = new ExpandedMediaControlsKey(SnapshotCoordinate(bounds.Width), SnapshotCoordinate(bounds.Height),
			GetForegroundColor(), GetContrastColor(), GetAccentColor(),
			_playingAmount, _pausedAmount, media.CanSkipPrevious, media.CanSkipNext, MusicVolume, showLyrics,
			IsLyricsDrawerOpen, ReduceMotion, _cornerRoundness, _lightSurface, scale);
		if (_expandedMediaControlsSnapshot != null && _expandedMediaControlsSnapshotKey == key)
		{
			DrawExpandedMediaControlsSnapshot(canvas, bounds, opacity);
			return true;
		}
		if (_expandedMediaControlsSnapshot != null)
		{
			_expandedMediaControlsSnapshot.Dispose();
			_expandedMediaControlsSnapshot = null;
			_expandedMediaControlsSnapshotKey = null;
			_expandedMediaControlsSnapshotDestination = default;
		}
		if (_expandedMediaControlsPendingKey != key)
		{
			_expandedMediaControlsPendingKey = key;
			return false;
		}
		SKRect local = SKRect.Inflate(new SKRect(0f, 0f, bounds.Width, bounds.Height), 12f, 12f);
		int left = (int)MathF.Floor(local.Left * scale);
		int top = (int)MathF.Floor(local.Top * scale);
		int right = (int)MathF.Ceiling(local.Right * scale);
		int bottom = (int)MathF.Ceiling(local.Bottom * scale);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 4096 || height > 2048 || (long)width * height > 1_000_000)
		{
			_expandedMediaControlsPendingKey = null;
			return false;
		}
		SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKSurfaceProperties properties = new(SKPixelGeometry.Unknown);
		using SKSurface? surface = canvas.Context is { IsAbandoned: false } context
			? SKSurface.Create(context, budgeted: true, info, properties)
			: SKSurface.Create(info);
		if (surface == null)
			return false;
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Scale(scale);
		target.Translate(-left / scale, -top / scale);
		SKRect localBounds = new(0f, 0f, bounds.Width, bounds.Height);
		DrawTransportControlsStatic(target, localBounds, media, 1f);
		DrawMediaVolumeControlsStatic(target, localBounds, media, 1f);
		SKImage? image = surface.Snapshot();
		if (image == null)
			return false;
		_expandedMediaControlsSnapshot = image;
		_expandedMediaControlsSnapshotDestination = new SKRect(left / scale, top / scale, right / scale, bottom / scale);
		_expandedMediaControlsSnapshotKey = key;
		_expandedMediaControlsPendingKey = null;
		DrawExpandedMediaControlsSnapshot(canvas, bounds, opacity);
		return true;
	}

	private void DrawExpandedMediaControlsSnapshot(SKCanvas canvas, SKRect bounds, float opacity)
	{
		byte alpha = (byte)Math.Clamp((int)MathF.Round(255f * opacity), 0, 255);
		SKRect destination = _expandedMediaControlsSnapshotDestination;
		destination.Offset(bounds.Left, bounds.Top);
		canvas.DrawImage(_expandedMediaControlsSnapshot!, destination, SnapshotDrawSampling(canvas),
			GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
	}

	// One device pixel per snapshot pixel is an exact blit; only pay for a mip chain
	// when the open-size zoom actually scales the snapshot down.
	private SKSamplingOptions SnapshotDrawSampling(SKCanvas canvas)
	{
		SKMatrix matrix = canvas.TotalMatrix;
		float scale = MathF.Max(1f, RenderScale);
		return MathF.Abs(matrix.ScaleX - scale) < 0.01f && MathF.Abs(matrix.ScaleY - scale) < 0.01f
			? SnapshotSampling
			: MipmapSampling;
	}

	private void RegisterExpandedMediaTransportHits(SKRect bounds)
	{
		float centerY = bounds.Top + 70f;
		SKRect previousButton = SKRect.Create(GetTransportLeft(bounds), centerY - 18f, 36f, 36f);
		SKRect playPauseButton = SKRect.Create(previousButton.Right + 4f, centerY - 24f, 48f, 48f);
		SKRect nextButton = SKRect.Create(playPauseButton.Right + 4f, centerY - 18f, 36f, 36f);
		RegisterHit(IslandHit.Previous, previousButton);
		RegisterHit(IslandHit.Next, nextButton);
		RegisterHit(IslandHit.PlayPause, playPauseButton);
	}

	private void RegisterExpandedMediaVolumeHits(SKRect bounds, MediaSnapshot media)
	{
		MusicVolume volume = MusicVolume;
		bool showLyrics = media.HasSession && (HasLyrics || IsLyricsDrawerOpen);
		float width = (showLyrics ? 24f + (volume.Available ? 10f : 0f) : 0f) + (volume.Available ? 108f : 0f);
		if (width <= 0f)
			return;
		float centerY = bounds.Top + 149f;
		float left = bounds.MidX - width / 2f;
		if (showLyrics)
		{
			SKRect lyricsButton = SKRect.Create(left, centerY - 11f, 24f, 22f);
			RegisterHit(IslandHit.Lyrics, SKRect.Inflate(lyricsButton, 2f, 2f));
			left = lyricsButton.Right + 10f;
		}
		if (!volume.Available)
			return;
		SKRect muteButton = SKRect.Create(left, centerY - 9f, 18f, 18f);
		SKRect slider = new SKRect(left + 24f, centerY - 7f, left + 108f, centerY + 7f);
		SKRect sliderHit = new SKRect(slider.Left - 7f, centerY - 9f, slider.Right + 7f, centerY + 9f);
		RegisterHit(IslandHit.MusicMute, SKRect.Inflate(muteButton, 3f, 2f));
		RegisterHit(IslandHit.MusicVolume, sliderHit);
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
		float leftFade = Math.Clamp(offset / 10f, 0f, 1f);
		byte alpha = (byte)(255f * (1f - leftFade));
		SKColor textColor = _textPaint.Color;
		if (_titleFadePaint == null || _titleFadeKey != (left, maxWidth, alpha, textColor))
		{
			SKShader shader = SKShader.CreateLinearGradient(new SKPoint(left, 0f), new SKPoint(viewport.Right, 0f),
				[textColor.WithAlpha((byte)(textColor.Alpha * alpha / 255f)), textColor, textColor, textColor.WithAlpha(0)],
				[0f, 10f / maxWidth, 1f - 12f / maxWidth, 1f], SKShaderTileMode.Clamp);
			_titleFadePaint ??= new SKPaint { IsAntialias = true };
			_titleFadePaint.Shader = shader;
			_titleFadePaint.Color = SKColors.White;
			_titleFadeShader?.Dispose();
			_titleFadeShader = shader;
			_titleFadeKey = (left, maxWidth, alpha, textColor);
		}
		int save = canvas.Save();
		try
		{
			canvas.ClipRect(viewport);
			float firstX = left - offset;
			float secondX = firstX + _measuredTrackWidth + gap;
			if (firstX + _measuredTrackWidth + 4f > viewport.Left)
				DrawText(canvas, title, firstX, baseline, SKTextAlign.Left, _titleFont, _titleFadePaint);
			if (secondX - 4f < viewport.Right)
				DrawText(canvas, title, secondX, baseline, SKTextAlign.Left, _titleFont, _titleFadePaint);
		}
		finally
		{
			canvas.Restore();
		}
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
		float hover = GetHitAlpha(IslandHit.PlayPause, IsPointInRect(pointer, playPauseButton));
		float press = GetHitScale(IslandHit.PlayPause, IsPressedHit(IslandHit.PlayPause, pointer, playPauseButton) || Context.GetPressBounce(IslandHit.PlayPause) > 0.3f);
		if (opacity >= 0.999f && hover <= 0.001f && press <= 0.001f &&
			IsSkipButtonIdle(previousButton, IslandHit.Previous, media.CanSkipPrevious, pointer) &&
			IsSkipButtonIdle(nextButton, IslandHit.Next, media.CanSkipNext, pointer) &&
			TryDrawTransportSnapshot(canvas, bounds, media, previousButton, playPauseButton, nextButton))
		{
			RegisterHit(IslandHit.Previous, previousButton);
			RegisterHit(IslandHit.Next, nextButton);
			RegisterHit(IslandHit.PlayPause, playPauseButton);
			return;
		}
		DrawSkipButton(canvas, previousButton, IslandHit.Previous, media.CanSkipPrevious, -1, opacity, pointer);
		DrawSkipButton(canvas, nextButton, IslandHit.Next, media.CanSkipNext, 1, opacity, pointer);
		DrawHoverHighlight(canvas, playPauseButton, 16f, hover, opacity);
		canvas.Save();
		float scale = 1f - 0.12f * press;
		canvas.Scale(scale, scale, playPauseButton.MidX, playPauseButton.MidY);
		DrawPlayPauseMorph(canvas, playPauseButton.MidX, playPauseButton.MidY, 30f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		canvas.Restore();
		RegisterHit(IslandHit.PlayPause, playPauseButton);
	}

	private bool IsSkipButtonIdle(SKRect bounds, IslandHit hit, bool enabled, SKPoint? pointer)
	{
		float hover = enabled ? GetHitAlpha(hit, IsPointInRect(pointer, bounds)) : GetHitAlpha(hit, false);
		return hover <= 0.001f && Context.GetPressBounce(hit) == 0f;
	}

	private void DrawTransportControlsStatic(SKCanvas canvas, SKRect bounds, MediaSnapshot media, float opacity)
	{
		float centerY = bounds.Top + 70f;
		SKRect previousButton = SKRect.Create(GetTransportLeft(bounds), centerY - 18f, 36f, 36f);
		SKRect playPauseButton = SKRect.Create(previousButton.Right + 4f, centerY - 24f, 48f, 48f);
		SKRect nextButton = SKRect.Create(playPauseButton.Right + 4f, centerY - 18f, 36f, 36f);
		DrawSkipButtonVisual(canvas, previousButton, media.CanSkipPrevious, -1, opacity, 0f, 0f);
		DrawSkipButtonVisual(canvas, nextButton, media.CanSkipNext, 1, opacity, 0f, 0f);
		DrawPlayPauseMorph(canvas, playPauseButton.MidX, playPauseButton.MidY, 30f,
			GetForegroundColor().WithAlpha((byte)(255f * opacity)));
	}

	private bool TryDrawTransportSnapshot(SKCanvas canvas, SKRect bounds, MediaSnapshot media,
		SKRect previousButton, SKRect playPauseButton, SKRect nextButton)
	{
		SKColor foreground = GetForegroundColor();
		SKMatrix matrix = canvas.TotalMatrix;
		var key = (bounds, foreground, _pausedAmount, media.CanSkipPrevious, media.CanSkipNext, matrix);
		if (_transportSnapshot != null && _transportSnapshotKey == key)
		{
			DrawTransportSnapshot(canvas);
			return true;
		}
		if (_transportSnapshot != null)
		{
			_transportSnapshot.Dispose();
			_transportSnapshot = null;
			_transportSnapshotKey = null;
			_transportSnapshotBounds = default;
		}
		if (_transportPendingKey != key)
		{
			_transportPendingKey = key;
			return false;
		}
		SKRect local = new SKRect(previousButton.Left - 2f, playPauseButton.Top - 2f,
			nextButton.Right + 2f, playPauseButton.Bottom + 2f);
		SKRect device = matrix.MapRect(local);
		int left = (int)MathF.Floor(device.Left);
		int top = (int)MathF.Floor(device.Top);
		int right = (int)MathF.Ceiling(device.Right);
		int bottom = (int)MathF.Ceiling(device.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 2048 || height > 256 || (long)width * height > 200_000)
		{
			_transportPendingKey = null;
			return false;
		}
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Translate(-left, -top);
		target.Concat(matrix);
		DrawTransportControlsStatic(target, bounds, media, 1f);
		SKImage? image = surface.Snapshot();
		if (image == null)
		{
			return false;
		}
		_transportSnapshot = image;
		_transportSnapshotBounds = new SKRectI(left, top, right, bottom);
		_transportSnapshotKey = key;
		_transportPendingKey = null;
		DrawTransportSnapshot(canvas);
		return true;
	}

	private void DrawTransportSnapshot(SKCanvas canvas)
	{
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_transportSnapshot!, _transportSnapshotBounds.Left, _transportSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
	}

	private void DrawSkipButton(SKCanvas canvas, SKRect bounds, IslandHit hit, bool enabled, int direction, float opacity, SKPoint? pointer)
	{
		float hover = (enabled ? GetHitAlpha(hit, IsPointInRect(pointer, bounds)) : GetHitAlpha(hit, false));
		float bounce = Context.GetPressBounce(hit) * 7f * (float)direction;
		DrawSkipButtonVisual(canvas, bounds, enabled, direction, opacity, hover, bounce);
		RegisterHit(hit, bounds);
	}

	private void DrawSkipButtonVisual(SKCanvas canvas, SKRect bounds, bool enabled, int direction, float opacity, float hover, float bounce)
	{
		DrawHoverHighlight(canvas, bounds, 12f, hover, opacity);
		SKColor color = GetForegroundColor().WithAlpha((byte)((float)(enabled ? 255 : 90) * opacity));
		DrawSkipIcon(canvas, (direction < 0) ? _previousTrackPath.Value : _nextTrackPath.Value, bounds.MidX + bounce, bounds.MidY, 20f, color);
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

	private void DisposePlaybackResources()
	{
		_transportPaint?.Dispose();
		_transportPaint = null;
		_playPauseIcon?.Dispose();
		_playPauseIcon = null;
		_playPauseBuilder?.Dispose();
		_playPauseBuilder = null;
		_titleFadePaint?.Dispose();
		_titleFadePaint = null;
		_titleFadeShader?.Dispose();
		_titleFadeShader = null;
		_mediaBadgeSnapshot?.Dispose();
		_mediaBadgeSnapshot = null;
		_mediaBadgeSnapshotKey = null;
		_mediaBadgePendingKey = null;
		_transportSnapshot?.Dispose();
		_transportSnapshot = null;
		_transportSnapshotKey = null;
		_transportPendingKey = null;
		_expandedMediaChromeSnapshot?.Dispose();
		_expandedMediaChromeSnapshot = null;
		_expandedMediaChromeSnapshotKey = null;
		_expandedMediaChromePendingKey = null;
		_expandedMediaControlsSnapshot?.Dispose();
		_expandedMediaControlsSnapshot = null;
		_expandedMediaControlsSnapshotKey = null;
		_expandedMediaControlsPendingKey = null;
		if (_previousTrackPath.IsValueCreated)
			_previousTrackPath.Value.Dispose();
		if (_nextTrackPath.IsValueCreated)
			_nextTrackPath.Value.Dispose();
	}
}
