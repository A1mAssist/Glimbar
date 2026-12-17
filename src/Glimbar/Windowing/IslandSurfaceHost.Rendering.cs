using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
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
	private SKImage? _backdrop;
	private float _backdropScale;
	private GlassBackdrop? _previewGlassBackdrop;

	private void PaintBackdrop(SKCanvas canvas, int width, int height, float dpiScale)
	{
		if (_backdrop == null || _backdrop.Width != width || _backdrop.Height != height || _backdropScale != dpiScale)
		{
			_previewGlassBackdrop = null;
			_backdrop?.Dispose();
			_backdrop = null;
			_backdrop = CreatePreviewBackdrop(width, height, dpiScale: dpiScale);
			_backdropScale = dpiScale;
			if (_backdrop != null)
			{
				_previewGlassBackdrop = new GlassBackdrop(_backdrop, new SKPointI(0, 0),
					EstimatePreviewLuminance(_backdrop), 1f);
			}
		}
		if (_backdrop != null)
		{
			canvas.DrawImage(_backdrop, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
		}
		else
		{
			DrawNeutralPreviewBackdrop(canvas, width, height);
			DrawPreviewFooterScrim(canvas, width, height, dpiScale);
		}
	}

	private void PresentFrame(IslandRenderer renderer, double now)
	{
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX) - 2;
		int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY) - 2;
		if (width < 8 || height < 8)
		{
			return;
		}

		var bitmap = _surfaceBitmap;
		if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
		{
			bitmap = new WriteableBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32, null);
			_surfaceBitmap = bitmap;
			_surfaceImage.Source = bitmap;
		}
		bitmap.Lock();
		try
		{
			var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var surface = SKSurface.Create(info, bitmap.BackBuffer, bitmap.BackBufferStride);
			if (surface != null)
			{
				DrawFrame(renderer, surface.Canvas, width, height, (float)dpi.DpiScaleY, now);
				bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
			}
		}
		finally
		{
			bitmap.Unlock();
		}
	}

	private void DrawFrame(IslandRenderer renderer, SKCanvas canvas, int width, int height, float dpiScale, double now)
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
		PaintBackdrop(canvas, width, height, dpiScale);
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
		_cardPanels.SetSidePlacement(renderer.Side != IslandSide.Top);
		renderer.StageHeight = availableHeight / _renderScale;
		renderer.SideCenterY = renderer.StageHeight * IslandWindow.GetSidePositionPercent(_settings, edge) / 100f;
		renderer.Pointer = _pointerPosition is SKPoint pointer && (_cardPanels.Mode == IslandMode.Expanded || PreviewPetActive)
			? ToDesignPoint(pointer) : null;
		renderer.MusicVolume = new MusicVolume(true, _volume, _isMuted, _volumeHintUntilSeconds);
		renderer.MediaMeterAvailable = true;
		// The preview has no media session; drive the compact visualizer with a scripted
		// peak so the settings surface demonstrates the real level-driven look.
		renderer.MediaLevel = _isPlaying ? 0.42f + 0.34f * MathF.Sin((float)now * 2.3f) : 0f;

		Song track = PreviewTracks[_trackIndex];
		DateTimeOffset timestamp = DateTimeOffset.Now;
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(_playbackSeconds),
			TimeSpan.FromSeconds(track.Length), timestamp, _isPlaying);
		var media = new MediaSnapshot(true, _isPlaying, track.Title, track.Artist, "Glimbar.Preview", timeline,
			canSeek: true, canSkipNext: true, canSkipPrevious: true, artworkVersion: _trackIndex + 1, album: track.Album);
		PanelContent content;
		if (PreviewPetActive && _previewPet != null)
		{
			PetPose pose = _previewPet.Update(now, !renderer.ReduceMotion);
			content = new PanelContent
			{
				Timer = _focusTimer,
				Idle = new IdleShow(IdleFaceKind.Pet, _previewPet.Definition.Kind, pose,
					PetCatalog.NormalizeName(_settings.IdlePetName), PetCatalog.NormalizeColorKey(_settings.IdlePetColor))
			};
		}
		else
		{
			content = new PanelContent { Timer = _focusTimer };
		}
		canvas.Save();
		canvas.Translate(_islandLeft, 0f);
		var artwork = _albumCovers[_trackIndex] ??= CreatePreviewCover(_trackIndex);
		renderer.DrawFrame(canvas, _renderScale, IslandWidth, _cardPanels, media, artwork,
			default, content, timestamp, now);
		canvas.Restore();
	}

	private float GetTopIslandLeft(int width, float previewScale, float size, float openScale)
	{
		float halfWidth = _metrics.ExpandedWidth / 2;
		float edge = (Math.Max(0, _settings.EdgeMargin) + halfWidth * Math.Max(1f, openScale)) * size * previewScale;
		float center = _settings.Position switch
		{
			IslandPosition.Left => edge,
			IslandPosition.Right => width - edge,
			_ => width / 2f
		};
		float halfOpenWidth = halfWidth * openScale * _renderScale;
		center = Math.Clamp(center, halfOpenWidth, Math.Max(halfOpenWidth, width - halfOpenWidth));
		return center - IslandWidth / 2f * _renderScale;
	}
}
