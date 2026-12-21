using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Motion;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class IslandSurfaceHost
{
	private const float PreviewDirtyMargin = 40f;
	private static readonly SKSamplingOptions NearestBackdropSampling = new(SKFilterMode.Nearest);
	private SKImage? _backdrop;
	private SKPaint? _backdropCopyPaint;
	private Task<SKImage?>? _backdropTask;
	private (int Width, int Height, float DpiScale)? _backdropRequested;
	private (int Width, int Height, float DpiScale)? _backdropReady;
	private readonly Task<SKImage?>?[] _coverTasks = new Task<SKImage?>?[PreviewTracks.Length];
	private GlassBackdrop? _previewGlassBackdrop;
	private SKSurface? _surface;
	private nint _surfaceBuffer;
	private int _surfaceStride;
	private Int32Rect _lastDirtyRect;

	private bool EnsureBackdrop(int width, int height, float dpiScale)
	{
		var request = (width, height, dpiScale);
		if (_backdropReady == request)
		{
			return false;
		}
		if (_backdropTask == null || _backdropRequested != request)
		{
			Task<SKImage?>? previousTask = _backdropTask;
			_backdropTask = null;
			_backdropRequested = null;
			DiscardImageTask(previousTask);
			bool hadBackdrop = _backdrop != null;
			_previewGlassBackdrop = null;
			_backdrop?.Dispose();
			_backdrop = null;
			_backdropReady = null;
			_backdropRequested = request;
			_backdropTask = Task.Run(() =>
			{
				try
				{
					return CreatePreviewBackdrop(width, height, dpiScale: dpiScale);
				}
				catch (Exception exception)
				{
					AppLogger.Log("Preview wallpaper: " + exception.Message);
					return (SKImage?)null;
				}
			});
			return hadBackdrop;
		}
		if (!_backdropTask.IsCompleted)
		{
			return false;
		}
		Task<SKImage?> completedTask = _backdropTask;
		_backdropTask = null;
		_backdropRequested = null;
		_backdropReady = request;
		SKImage? image = completedTask.Status == TaskStatus.RanToCompletion ? completedTask.Result : null;
		if (image == null)
		{
			return false;
		}
		_previewGlassBackdrop = null;
		_backdrop = image;
		_previewGlassBackdrop = new GlassBackdrop(_backdrop, new SKPointI(0, 0),
			EstimatePreviewLuminance(_backdrop), 1f);
		return true;
	}

	private bool HasPendingPreviewAssets
	{
		get
		{
			if (_backdropTask != null)
			{
				return true;
			}
			for (int index = 0; index < _coverTasks.Length; index++)
			{
				if (_coverTasks[index] != null)
				{
					return true;
				}
			}
			return false;
		}
	}

	private void StartPreviewCoverPreload()
	{
		for (int index = 0; index < PreviewTracks.Length; index++)
		{
			int trackIndex = index;
			_coverTasks[trackIndex] ??= Task.Run(() => CreatePreviewCoverThumbnail(trackIndex));
		}
	}

	private bool AdoptReadyPreviewCovers()
	{
		bool currentTrackReady = false;
		for (int index = 0; index < _coverTasks.Length; index++)
		{
			Task<SKImage?>? task = _coverTasks[index];
			if (task == null || !task.IsCompleted)
			{
				continue;
			}
			_coverTasks[index] = null;
			SKImage? cover = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
			if (cover == null)
			{
				continue;
			}
			_albumCovers[index]?.Dispose();
			_albumCovers[index] = cover;
			currentTrackReady |= index == _trackIndex;
		}
		return currentTrackReady;
	}

	private void DiscardPendingPreviewAssets()
	{
		Task<SKImage?>? backdropTask = _backdropTask;
		_backdropTask = null;
		_backdropRequested = null;
		_backdropReady = null;
		DiscardImageTask(backdropTask);
		for (int index = 0; index < _coverTasks.Length; index++)
		{
			Task<SKImage?>? coverTask = _coverTasks[index];
			_coverTasks[index] = null;
			DiscardImageTask(coverTask);
		}
	}

	private static void DiscardImageTask(Task<SKImage?>? task)
	{
		if (task == null)
		{
			return;
		}
		_ = task.ContinueWith(static completed =>
		{
			if (completed.Status == TaskStatus.RanToCompletion)
			{
				completed.Result?.Dispose();
			}
		}, TaskScheduler.Default);
	}

	private void PaintBackdrop(SKCanvas canvas, int width, int height, float dpiScale)
	{
		if (_backdrop != null)
		{
			// The preview backdrop is always opaque; Src lets Skia copy instead of blending.
			_backdropCopyPaint ??= new SKPaint { BlendMode = SKBlendMode.Src };
			canvas.DrawImage(_backdrop, 0, 0, NearestBackdropSampling, _backdropCopyPaint);
		}
		else
		{
			DrawNeutralPreviewBackdrop(canvas, width, height);
			DrawPreviewFooterScrim(canvas, width, height, dpiScale);
		}
	}

	private void ReleaseSurfaceBitmap(bool clearImage)
	{
		_surface?.Dispose();
		_surface = null;
		_surfaceBuffer = 0;
		_surfaceStride = 0;
		_surfaceBitmap = null;
		_lastDirtyRect = default;
		if (clearImage)
		{
			_surfaceImage.Source = null;
		}
	}

	private bool PresentFrame(IslandRenderer renderer, double now, bool fullFrame)
	{
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX) - 2;
		int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY) - 2;
		if (width < 8 || height < 8)
		{
			return false;
		}

		var bitmap = _surfaceBitmap;
		if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
		{
			_surface?.Dispose();
			_surface = null;
			_surfaceBuffer = 0;
			_surfaceStride = 0;
			_lastDirtyRect = default;
			bitmap = new WriteableBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32, null);
			_surfaceBitmap = bitmap;
			_surfaceImage.Source = bitmap;
			fullFrame = true;
		}
		var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		bitmap.Lock();
		try
		{
			nint buffer = bitmap.BackBuffer;
			int stride = bitmap.BackBufferStride;
			if (_surface == null || _surfaceBuffer != buffer || _surfaceStride != stride)
			{
				_surface?.Dispose();
				_surface = SKSurface.Create(info, buffer, stride);
				_surfaceBuffer = buffer;
				_surfaceStride = stride;
				_lastDirtyRect = default;
				fullFrame = true;
			}
			if (_surface == null)
			{
				return false;
			}
			_surface.Canvas.RestoreToCount(0);
			Int32Rect dirty = DrawFrame(renderer, _surface.Canvas, width, height, (float)dpi.DpiScaleY, now, fullFrame);
			if (dirty.Width <= 0 || dirty.Height <= 0)
			{
				return false;
			}
			bitmap.AddDirtyRect(dirty);
			return true;
		}
		finally
		{
			bitmap.Unlock();
		}
	}

	private Int32Rect DrawFrame(IslandRenderer renderer, SKCanvas canvas, int width, int height, float dpiScale, double now, bool fullFrame)
	{
		const float FooterHeight = 38f;
		float availableHeight = height - FooterHeight * dpiScale;
		float size = Math.Clamp(_settings.Size, AppSettings.MinSize, AppSettings.MaxSize) / 100f;
		float openScale = _settings.OpenScale;
		float topGap = _settings.Shape == IslandShape.Notch ? 0f : _settings.TopGapDip;
		float fit = MathF.Min(width * 0.86f / _metrics.ExpandedWidth, availableHeight / (_metrics.MusicHeight + topGap));
		float openFit = MathF.Min(width * 0.94f / (_metrics.ExpandedWidth * openScale * size),
			availableHeight / ((_metrics.MusicHeight * openScale + topGap) * size));
		float previewScale = MathF.Min(fit, openFit);
		_renderScale = previewScale * size;
		if (EnsureBackdrop(width, height, dpiScale))
		{
			fullFrame = true;
		}
		renderer.IslandBackdrop = _previewGlassBackdrop;
		renderer.WindowOrigin = new SKPointI(0, 0);

		var edge = IslandWindow.GetRequestedEdge(_settings.Position);
		renderer.Side = IslandWindow.GetIslandSide(edge);
		_islandLeft = renderer.Side switch
		{
			IslandSide.Left => -renderer.StagePadding * _renderScale,
			IslandSide.Right => width - (IslandWidth - renderer.StagePadding) * _renderScale,
			_ => GetTopIslandLeft(width, previewScale, size, openScale)
		};
		_cardPanels.SetSidePlacement(renderer.Side is IslandSide.Left or IslandSide.Right);
		renderer.StageHeight = availableHeight / _renderScale;
		renderer.SideCenterY = renderer.StageHeight * IslandWindow.GetSidePositionPercent(_settings, edge) / 100f;
		SKRect islandBounds = renderer.GetIslandBounds(_cardPanels, IslandWidth);
		Int32Rect changed = ComputeDirtyRect(islandBounds, width, height);
		if (changed.Width <= 0 || changed.Height <= 0)
		{
			fullFrame = true;
			changed = new Int32Rect(0, 0, width, height);
		}
		Int32Rect dirty = fullFrame || _lastDirtyRect.Width <= 0 || _lastDirtyRect.Height <= 0
			? new Int32Rect(0, 0, width, height)
			: UnionRect(_lastDirtyRect, changed);
		renderer.Pointer = _pointerPosition is SKPoint pointer && (_cardPanels.Mode == IslandMode.Expanded || PreviewPetActive)
			? ToDesignPoint(pointer) : null;
		renderer.MusicVolume = new MusicVolume(true, _volume, _isMuted, _volumeHintUntilSeconds);
		renderer.MediaMeterAvailable = true;
		// The preview has no media session; drive the compact visualizer with a scripted
		// peak so the settings surface demonstrates the real level-driven look.
		renderer.MediaLevel = _isPlaying ? 0.42f + 0.34f * MathF.Sin((float)now * 2.3f) : 0f;

		Song track = PreviewTracks[_trackIndex];
		DateTimeOffset timestamp = DateTimeOffset.Now;
		MediaSnapshot media = GetPreviewMedia(track, timestamp);
		_cardPanels.SetCompactMediaTitleWidth(renderer.MeasureCompactMediaWidth(media, _cardPanels.CompactArtworkInset));
		if (PreviewPetActive && _previewPet != null)
		{
			PetPose pose = _previewPet.Update(now, !renderer.ReduceMotion);
			_previewContent.Idle = new IdleShow(IdleFaceKind.Pet, _previewPet.Definition.Kind, pose,
				PetCatalog.NormalizeName(_settings.IdlePetName), PetCatalog.NormalizeColorKey(_settings.IdlePetColor));
		}
		else
		{
			_previewContent.Idle = default;
		}
		canvas.Save();
		try
		{
			canvas.ClipRect(new SKRect(dirty.X, dirty.Y, dirty.X + dirty.Width, dirty.Y + dirty.Height),
				SKClipOperation.Intersect, antialias: false);
			PaintBackdrop(canvas, width, height, dpiScale);
			canvas.Save();
			try
			{
				canvas.Translate(_islandLeft, 0f);
				var artwork = _albumCovers[_trackIndex];
				renderer.DrawFrame(canvas, _renderScale, IslandWidth, _cardPanels, media, artwork,
					default, _previewContent, timestamp, now);
			}
			finally
			{
				canvas.Restore();
			}
		}
		finally
		{
			canvas.Restore();
		}
		_lastDirtyRect = changed;
		return dirty;
	}

	private MediaSnapshot GetPreviewMedia(Song track, DateTimeOffset timestamp)
	{
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(_playbackSeconds),
			TimeSpan.FromSeconds(track.Length), timestamp, _isPlaying);
		if (_previewMedia == null)
		{
			_previewMedia = new MediaSnapshot(true, _isPlaying, track.Title, track.Artist, "Glimbar.Preview", timeline,
				canSeek: true, canSkipNext: true, canSkipPrevious: true, artworkVersion: _trackIndex + 1, album: track.Album);
			_previewMediaTrackIndex = _trackIndex;
			return _previewMedia;
		}
		MediaSnapshot media = _previewMedia;
		media.IsPlaying = _isPlaying;
		media.Timeline = timeline;
		if (_previewMediaTrackIndex != _trackIndex)
		{
			media.Title = track.Title;
			media.Artist = track.Artist;
			media.Album = track.Album;
			media.ArtworkVersion = _trackIndex + 1;
			_previewMediaTrackIndex = _trackIndex;
		}
		return media;
	}

	private Int32Rect ComputeDirtyRect(SKRect bounds, int width, int height)
	{
		int left = (int)MathF.Floor(_islandLeft + (bounds.Left - PreviewDirtyMargin) * _renderScale);
		int top = (int)MathF.Floor((bounds.Top - PreviewDirtyMargin) * _renderScale);
		int right = (int)MathF.Ceiling(_islandLeft + (bounds.Right + PreviewDirtyMargin) * _renderScale);
		int bottom = (int)MathF.Ceiling((bounds.Bottom + PreviewDirtyMargin) * _renderScale);
		int clampedLeft = Math.Clamp(left, 0, width);
		int clampedTop = Math.Clamp(top, 0, height);
		int clampedRight = Math.Clamp(right, 0, width);
		int clampedBottom = Math.Clamp(bottom, 0, height);
		return new Int32Rect(clampedLeft, clampedTop, Math.Max(0, clampedRight - clampedLeft), Math.Max(0, clampedBottom - clampedTop));
	}

	private static Int32Rect UnionRect(Int32Rect first, Int32Rect second)
	{
		int left = Math.Min(first.X, second.X);
		int top = Math.Min(first.Y, second.Y);
		int right = Math.Max(first.X + first.Width, second.X + second.Width);
		int bottom = Math.Max(first.Y + first.Height, second.Y + second.Height);
		return new Int32Rect(left, top, right - left, bottom - top);
	}

	private float GetTopIslandLeft(int width, float previewScale, float size, float openScale)
	{
		float halfWidth = _metrics.ExpandedWidth / 2;
		float edge = (Math.Max(0, _settings.EdgeMargin) + halfWidth * Math.Max(1f, openScale)) * size * previewScale;
		float center = _settings.Position switch
		{
			IslandPosition.Left => edge,
			IslandPosition.Right => width - edge,
			_ => width * _settings.HorizontalPositionPercent / 100f
		};
		float halfOpenWidth = halfWidth * openScale * _renderScale;
		center = Math.Clamp(center, halfOpenWidth, Math.Max(halfOpenWidth, width - halfOpenWidth));
		return center - IslandWidth / 2f * _renderScale;
	}
}
