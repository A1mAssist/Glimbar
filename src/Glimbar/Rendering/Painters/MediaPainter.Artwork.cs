using System;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class MediaPainter
{
	private int _requestedTrackDirection = 1;
	private double _trackChangeRequestedAt = double.NegativeInfinity;
	private float _pausedAmount;
	private float _playingAmount = 1f;
	private float _albumBackgroundAmount = 1f;
	private double _trackPlaybackSeconds;
	private string _lastMediaAppId = "";
	private string _lastTrackTitle = "";
	private string _lastTrackArtist = "";
	private bool _hasLastTrack;
	private SKImage? _fallbackArtwork;
	private string _displayedTrackTitle = "";
	private string _displayedTrackArtist = "";
	private double _trackTransitionStart = double.NegativeInfinity;
	private int _trackTransitionDirection = 1;
	private SKImage? _ownedArtwork;
	private SKImage? _outgoingFlipArtwork;
	private SKImage? _lastArtwork;
	private MusicCardArtwork? _musicCardArtwork;
	private Task<MusicCardArtwork>? _artworkTask;
	private SKColor _albumTextColor = new SKColor(239, 237, 232, 153);
	private SKColor _albumAccentColor = SKColors.White;
	private bool _albumColorsInitialized;
	private bool _trackArtworkPending;
	private SKImage? _artworkSnapshot;
	private SKRectI _artworkSnapshotBounds;
	private int _artworkGeneration;
	private (SKRect Bounds, float Radius, SKMatrix Matrix, int Generation)? _artworkSnapshotKey;
	private (SKRect Bounds, float Radius, SKMatrix Matrix, int Generation)? _artworkSnapshotPendingKey;

	internal float PlayingAmount => _playingAmount;
	internal float AlbumBackgroundAmount => _albumBackgroundAmount;
	internal SKImage? OwnedArtwork => _ownedArtwork;
	internal SKImage? OutgoingFlipArtwork => _outgoingFlipArtwork;
	internal double TrackTransitionStart => _trackTransitionStart;
	internal int TrackTransitionDirection => _trackTransitionDirection;
	internal MusicCardArtwork? MusicCardArtwork => _musicCardArtwork;

	internal void BeginTrackTransition(int direction)
	{
		_requestedTrackDirection = direction;
		_trackChangeRequestedAt = _animationClock;
	}

	private SKColor GetMediaAccentColor()
	{
		if (!(_musicCardArtwork?.AlbumTint).HasValue)
		{
			return GetAccentColor();
		}
		return _albumAccentColor;
	}

	internal void UpdateMediaAppearance(MediaSnapshot media, SKImage? artwork, in MediaPaintState panel)
	{
		_lightSurface = panel.LightSurface;
		_cornerRoundness = panel.CornerRoundness;
		_fallbackArtwork = artwork is null ? MediaSourceIcon : null;
		bool expanded = panel.ExpandedOpacity > 0.001f;
		UpdateTrackIdentity(media);
		SyncAlbumArtwork(artwork);
		float deltaSeconds = _frameDeltaSeconds;
		bool backdropAnimating = UpdateBackdropPalette(deltaSeconds);
		var (targetText, targetAccent) = ResolveAlbumColors(_musicCardArtwork?.AlbumTint);
		if (!_albumColorsInitialized || ReduceMotion)
		{
			_albumTextColor = targetText;
			_albumAccentColor = targetAccent;
			_albumColorsInitialized = true;
		}
		else
		{
			float amount = 1f - MathF.Exp(-deltaSeconds * 8f);
			_albumTextColor = EaseColorTowardsTarget(_albumTextColor, targetText, amount);
			_albumAccentColor = EaseColorTowardsTarget(_albumAccentColor, targetAccent, amount);
		}

		float playing = media.IsPlaying ? 1f : 0f;
		float paused = media.IsPlaying ? 0f : 1f;
		float background = UseAlbumBackground ? 1f : 0f;
		_playingAmount = EaseValueTowardsTarget(_playingAmount, playing, 8f, deltaSeconds);
		_pausedAmount = EaseValueTowardsTarget(_pausedAmount, paused, 14f, deltaSeconds);
		_albumBackgroundAmount = EaseValueTowardsTarget(_albumBackgroundAmount, background, 5f, deltaSeconds);
		if (!IsAnimationPending(_playingAmount, playing)) _playingAmount = playing;
		if (!IsAnimationPending(_pausedAmount, paused)) _pausedAmount = paused;
		if (!IsAnimationPending(_albumBackgroundAmount, background)) _albumBackgroundAmount = background;
		if (media.IsPlaying)
		{
			_trackPlaybackSeconds += deltaSeconds;
		}
		bool albumColorsPending = _albumTextColor != targetText || _albumAccentColor != targetAccent;
		bool visualizerColorPending = !UseThemeVisualizerColor && _albumAccentColor != targetAccent;
		bool flipping = IsTrackFlipActive();
		if (flipping)
		{
			RequestAnimationFrameIfMotionEnabled("TrackFlip");
		}
		if (backdropAnimating
			|| visualizerColorPending
			|| flipping
			|| (expanded && (IsAnimationPending(_playingAmount, playing)
				|| IsAnimationPending(_pausedAmount, paused)
				|| IsAnimationPending(_albumBackgroundAmount, background)
				|| albumColorsPending
				|| _animationClock - _trackTransitionStart < 0.52)))
		{
			RequestRedraw();
		}
	}

	private void UpdateTrackIdentity(MediaSnapshot media)
	{
		_trackArtworkPending = media.ArtworkPending;
		bool changed = !_hasLastTrack || media.AppId != _lastMediaAppId || media.Title != _lastTrackTitle || media.Artist != _lastTrackArtist;
		if (changed)
		{
			if (_hasLastTrack && !ReduceMotion)
			{
				BeginTrackFlip();
			}
			else
			{
				if (ReduceMotion)
				{
					_ownedArtwork?.Dispose();
					_ownedArtwork = null;
					ClearOutgoingFlipArtwork();
					_artworkGeneration++;
				}
				_trackChangeRequestedAt = double.NegativeInfinity;
			}
			_trackPlaybackSeconds = 0.0;
			_lastMediaAppId = media.AppId;
			_lastTrackTitle = media.Title;
			_lastTrackArtist = media.Artist;
			_hasLastTrack = true;
		}
		// Keep the previous song visible during the outgoing half of the flip.
		if (_animationClock - _trackTransitionStart >= 0.2)
		{
			_displayedTrackTitle = media.Title;
			_displayedTrackArtist = media.Artist;
		}
	}

	private void BeginTrackFlip()
	{
		_trackTransitionStart = _animationClock;
		_trackTransitionDirection = _animationClock - _trackChangeRequestedAt < 4.0 ? _requestedTrackDirection : 1;
		if (_trackTransitionDirection != 0)
			BeginFlipArtwork();
		_trackChangeRequestedAt = double.NegativeInfinity;
	}

	private (SKColor Text, SKColor Accent) ResolveAlbumColors(AlbumTint? albumTint)
	{
		if (albumTint is not { } tint)
		{
			return (GetMutedTextColor(153, 1f), GetAccentColor());
		}
		SKColor text = new(tint.Text.R, tint.Text.G, tint.Text.B);
		SKColor accent = new(tint.Strong.R, tint.Strong.G, tint.Strong.B);
		if (UseAlbumBackground)
		{
			text = IslandPaintColors.Blend(text, GetForegroundColor(), 0.5f);
		}
		if (_lightSurface)
		{
			text = IslandPaintColors.Blend(text, GetForegroundColor(), 0.6f);
			if (Theme.Chroma is not null)
			{
				accent = IslandPaintColors.Blend(accent, GetForegroundColor(), 0.6f);
			}
			else if ((accent.Red * 299 + accent.Green * 587 + accent.Blue * 114) / 1000 > 150)
			{
				// Cover accents are shaped for a dark pill; darken bright ones on white surfaces.
				accent = IslandPaintColors.Blend(accent, GetForegroundColor(), 0.5f);
			}
		}
		return (text, accent);
	}

	private void SyncAlbumArtwork(SKImage? image)
	{
		if (image != _lastArtwork)
		{
			_lastArtwork = image;
			ReplaceOwnedArtwork(image);
			_artworkTask?.ContinueWith((Task<MusicCardArtwork> task) =>
			{
				if (task.Status == TaskStatus.RanToCompletion)
				{
					task.Result.Dispose();
				}
			}, TaskScheduler.Default);
			_artworkTask = null;
			if (image == null)
			{
				_musicCardArtwork?.Dispose();
				_musicCardArtwork = null;
			}
			else
			{
				SKImage? thumbnail = MusicCardArtwork.CreateArtworkThumbnail(image);
				if (thumbnail != null)
				{
					_artworkTask = Task.Run(() =>
					{
						using (thumbnail)
						{
							return MusicCardArtwork.CreateFromArtwork(thumbnail);
						}
					});
				}
			}
		}
		else if (_ownedArtwork == null && image != null && !_trackArtworkPending)
		{
			_ownedArtwork = CloneOwnedArtwork(image);
			_artworkGeneration++;
		}
		if (!IsTrackFlipActive())
		{
			ClearOutgoingFlipArtwork();
		}
		Task<MusicCardArtwork>? pendingArtwork = _artworkTask;
		if (pendingArtwork != null && pendingArtwork.IsCompleted)
		{
			_artworkTask = null;
			if (pendingArtwork.Status == TaskStatus.RanToCompletion)
			{
				_musicCardArtwork?.Dispose();
				_musicCardArtwork = pendingArtwork.Result;
			}
		}
		if (_artworkTask != null)
		{
			Context.RequestAnimationFrame("SyncLook");
		}
	}

	internal void DrawArtwork(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, SKImage? artwork, float opacity)
	{
		if (_mediaCompositeApplied && opacity >= 0.999f)
		{
			return;
		}
		float size = panel.ArtworkSize;
		SKRect artworkBounds = GetAlbumArtworkBounds(bounds, panel);
		float radius = ScaleByPanelFactor(panel.ArtworkRadius);
		SKImage? displayedArtwork = _trackArtworkPending && _ownedArtwork == null ? null : artwork;
		if (!ReduceMotion)
		{
			double elapsed = _animationClock - _trackTransitionStart;
			if (_trackTransitionDirection != 0 && elapsed >= 0.0 && elapsed < 0.44)
			{
				displayedArtwork = elapsed < 0.18 ? _outgoingFlipArtwork : (_ownedArtwork ?? (_trackArtworkPending ? null : artwork));
			}
			else if (_trackArtworkPending && _ownedArtwork == null)
			{
				displayedArtwork = null;
			}
			else if (_ownedArtwork != null)
			{
				displayedArtwork = _ownedArtwork;
			}
		}
		else if (_ownedArtwork != null && canvas.Context == null)
		{
			displayedArtwork = _ownedArtwork;
		}
		canvas.Save();
		ApplyAlbumArtworkTransform(canvas, artworkBounds, panel);
		if (displayedArtwork is not null && ReferenceEquals(displayedArtwork, _ownedArtwork)
			&& TryDrawArtworkSnapshot(canvas, artworkBounds, radius, opacity, panel))
		{
			canvas.Restore();
			return;
		}
		if (displayedArtwork == null)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(31f * opacity));
			DrawRoundRect(canvas, artworkBounds, radius, _fillPaint);
			SKImage? fallbackIcon = _fallbackArtwork ?? MediaSourceIcon;
			if (fallbackIcon != null)
			{
				float iconSize = MathF.Round(size * 0.56f);
				SKRect dest = SKRect.Create(artworkBounds.MidX - iconSize / 2f, artworkBounds.MidY - iconSize / 2f, iconSize, iconSize);
				canvas.DrawImage(fallbackIcon, dest, MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			}
			canvas.Restore();
			return;
		}
		ClipRoundRect(canvas, artworkBounds, radius);
		if (opacity < 0.999f)
		{
			canvas.DrawImage(displayedArtwork, GetAspectFillRect(displayedArtwork, artworkBounds), MipmapSampling, GetSolidPaintForColor(GetForegroundColor().WithAlpha((byte)(255f * opacity))));
		}
		else
		{
			canvas.DrawImage(displayedArtwork, GetAspectFillRect(displayedArtwork, artworkBounds), MipmapSampling);
		}
		float dimming = GetPausedArtworkDimming(panel);
		if (dimming > 0.003f)
		{
			_fillPaint.Color = SKColors.Black.WithAlpha((byte)(255f * dimming * opacity));
			canvas.DrawRect(artworkBounds, _fillPaint);
		}
		canvas.Restore();
	}

	private bool TryDrawArtworkSnapshot(SKCanvas canvas, SKRect artworkBounds, float radius, float opacity, in MediaPaintState panel)
	{
		bool expanded = panel.ExpandedOpacity > 0.001f;
		bool stable = opacity == 1f && !IsTrackFlipActive()
			&& GetPausedArtworkDimming(panel) <= 0.003f
			&& (!expanded || (panel.CurrentPanel == CardPanel.Media && panel.ExpandedOpacity >= 0.999f
				&& MathF.Abs(_playingAmount - 1f) <= 0.001f));
		if (!stable)
		{
			_artworkSnapshotPendingKey = null;
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		var key = (artworkBounds, radius, matrix, _artworkGeneration);
		if (_artworkSnapshot is not null && _artworkSnapshotKey == key)
		{
			DrawArtworkSnapshot(canvas);
			return true;
		}
		if (_artworkGeneration == 0 || _artworkSnapshotPendingKey != key)
		{
			_artworkSnapshotPendingKey = key;
			return false;
		}
		SKRect device = matrix.MapRect(artworkBounds);
		int left = (int)MathF.Floor(device.Left);
		int top = (int)MathF.Floor(device.Top);
		int width = (int)MathF.Ceiling(device.Right) - left;
		int height = (int)MathF.Ceiling(device.Bottom) - top;
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || (long)width * height > 4_000_000)
		{
			_artworkSnapshotPendingKey = null;
			return false;
		}
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface is null)
		{
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Translate(-left, -top);
		target.Concat(matrix);
		DrawArtworkVector(target, artworkBounds, radius, _ownedArtwork!);
		SKImage? captured = surface.Snapshot();
		if (captured is null)
		{
			return false;
		}
		_artworkSnapshot?.Dispose();
		_artworkSnapshot = captured;
		_artworkSnapshotBounds = new SKRectI(left, top, left + width, top + height);
		_artworkSnapshotKey = _artworkSnapshotPendingKey;
		_artworkSnapshotPendingKey = null;
		DrawArtworkSnapshot(canvas);
		return true;
	}

	private void DrawArtworkSnapshot(SKCanvas canvas)
	{
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_artworkSnapshot!, _artworkSnapshotBounds.Left, _artworkSnapshotBounds.Top, new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
	}

	private void DrawArtworkVector(SKCanvas canvas, SKRect artworkBounds, float radius, SKImage artwork)
	{
		canvas.Save();
		ClipRoundRect(canvas, artworkBounds, radius);
		canvas.DrawImage(artwork, GetAspectFillRect(artwork, artworkBounds), MipmapSampling);
		canvas.Restore();
	}

	private void BeginFlipArtwork()
	{
		_outgoingFlipArtwork?.Dispose();
		_outgoingFlipArtwork = _ownedArtwork;
		_ownedArtwork = null;
	}

	private void ClearOutgoingFlipArtwork()
	{
		_outgoingFlipArtwork?.Dispose();
		_outgoingFlipArtwork = null;
	}

	private void ReplaceOwnedArtwork(SKImage? image)
	{
		SKImage? owned = CloneOwnedArtwork(image);
		_ownedArtwork?.Dispose();
		_ownedArtwork = owned;
		_artworkGeneration++;
	}

	private static SKImage? CloneOwnedArtwork(SKImage? image)
	{
		if (image == null)
		{
			return null;
		}
		try
		{
			using SKBitmap bitmap = SKBitmap.FromImage(image);
			if (bitmap == null)
			{
				return null;
			}
			bitmap.SetImmutable();
			return SKImage.FromBitmap(bitmap);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Media artwork snapshot: " + exception.Message);
			return null;
		}
	}

	internal bool IsTrackFlipActive()
	{
		if (ReduceMotion || _trackTransitionDirection == 0)
		{
			return false;
		}
		double elapsed = _animationClock - _trackTransitionStart;
		return elapsed >= 0.0 && elapsed < 0.44;
	}

	internal static SKRect GetAlbumArtworkBounds(SKRect bounds, in MediaPaintState panel)
	{
		return SKRect.Create(bounds.Left + panel.ArtworkAnchor.X, bounds.Top + panel.ArtworkAnchor.Y,
			panel.ArtworkSize, panel.ArtworkSize);
	}

	private void ApplyAlbumArtworkTransform(SKCanvas canvas, SKRect bounds, in MediaPaintState panel)
	{
		float expansion = ((panel.CurrentPanel == CardPanel.Media) ? panel.ExpandedOpacity : 0f);
		float angle = GetTrackFlipAngle();
		if (expansion <= 0.001f && angle == 0f)
		{
			return;
		}
		ApplyTrackFlipTransform(canvas, bounds, angle);
		float scale = 1f - 0.14f * (1f - _playingAmount) * expansion;
		if (scale != 1f)
		{
			float midX = bounds.MidX;
			float midY = bounds.MidY;
			canvas.Concat(SKMatrix.CreateTranslation(midX, midY).PreConcat(SKMatrix.CreateScale(scale, scale))
				.PreConcat(SKMatrix.CreateTranslation(0f - midX, 0f - midY)));
		}
	}

	internal void ApplyTrackFlipTransform(SKCanvas canvas, SKRect bounds, float angle)
	{
		if (angle == 0f)
		{
			return;
		}
		float midX = bounds.MidX;
		float midY = bounds.MidY;
		float radians = angle * MathF.PI / 180f;
		// The old fixed depth was tuned for the 74px expanded cover.
		float depth = MathF.Max(1f, 260f * bounds.Width / _metrics.ExpandedArtSize);
		SKMatrix matrix = new SKMatrix(MathF.Cos(radians), 0f, 0f, 0f, 1f, 0f, (0f - MathF.Sin(radians)) / depth, 0f, 1f);
		canvas.Concat(SKMatrix.CreateTranslation(midX, midY).PreConcat(matrix)
			.PreConcat(SKMatrix.CreateTranslation(0f - midX, 0f - midY)));
	}

	internal float GetPausedArtworkDimming(in MediaPaintState panel)
	{
		if (panel.CurrentPanel != CardPanel.Media)
		{
			return 0f;
		}
		return 0.45f * (1f - _playingAmount) * panel.ExpandedOpacity;
	}

	internal float GetTrackFlipAngle()
	{
		double elapsed = _animationClock - _trackTransitionStart;
		if (elapsed < 0.0 || elapsed >= 0.44)
		{
			return 0f;
		}
		if (elapsed < 0.18)
		{
			float exitProgress = (float)(elapsed / 0.18);
			return (float)_trackTransitionDirection * 90f * exitProgress * exitProgress;
		}
		float entryProgress = (float)((elapsed - 0.18) / 0.26);
		return (float)(-_trackTransitionDirection) * 90f * (1f - EaseOutBack(entryProgress));
	}

	private static float EaseOutBack(float progress)
	{
		float offset = progress - 1f;
		return 1f + 2.1f * offset * offset * offset + 1.1f * offset * offset;
	}

	private void DisposeArtworkResources()
	{
		_trackArtworkPending = false;
		_artworkSnapshot?.Dispose();
		_artworkSnapshot = null;
		_artworkSnapshotKey = null;
		_artworkSnapshotPendingKey = null;
		_ownedArtwork?.Dispose();
		_ownedArtwork = null;
		_outgoingFlipArtwork?.Dispose();
		_outgoingFlipArtwork = null;
		_musicCardArtwork?.Dispose();
		_musicCardArtwork = null;
		_artworkTask?.ContinueWith((Task<MusicCardArtwork> artworkTask) =>
		{
			if (artworkTask.Status == TaskStatus.RanToCompletion)
			{
				artworkTask.Result.Dispose();
			}
		}, TaskScheduler.Default);
		_artworkTask = null;
	}
}
