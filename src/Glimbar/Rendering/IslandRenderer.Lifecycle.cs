using System.Threading.Tasks;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	internal IslandRenderer CreateWarmUpRenderer()
	{
		IslandRenderer islandRenderer = new IslandRenderer(_metrics);
		islandRenderer.Theme = Theme;
		islandRenderer.HighContrast = HighContrast;
		islandRenderer.ReduceMotion = ReduceMotion;
		islandRenderer.UseVisualizerBars = UseVisualizerBars;
		islandRenderer.UseThemeVisualizerColor = UseThemeVisualizerColor;
		islandRenderer.NetworkInBits = NetworkInBits;
		islandRenderer.StatsFahrenheit = StatsFahrenheit;
		islandRenderer.OverlayBars = OverlayBars;
		islandRenderer.Side = Side;
		islandRenderer.OpenScale = OpenScale;
		islandRenderer.ProgressBarStyle = ProgressBarStyle;
		islandRenderer.UseAlbumBackground = UseAlbumBackground;
		islandRenderer.ShareSheetAvailable = ShareSheetAvailable;
		return islandRenderer;
	}

	public void Dispose()
	{
		ClearTextShapeCache();
		ClearGlyphAtlasCache();
		DisposeFrameGraphResources();
		ClearFontAndLayoutCaches();
		_titleShaper?.Dispose();
		_titleShaper = null;
		DisposePanelFonts();
		_roundedClip?.Dispose();
		_fillPaint.Dispose();
		_edgePaint.Dispose();
		_textPaint.Dispose();
		_hairlineStrokePaint.Dispose();
		_solidPaint.Dispose();
		_presenceLayerPaint.Dispose();
		DisposeGlowMaskFilters();
		_glowPaint.Dispose();
		_glassHighlightPaint.Dispose();
		_surfaceShaderPaint?.Dispose();
		_glassHighlightShader?.Dispose();
		_islandPath?.Dispose();
		_innerEdgePath?.Dispose();
		ClearRoundRectMeasureCache();
		_measurePathBuilder.Dispose();
		DisposeAlbumBackdropResources();
		_transportPaint?.Dispose();
		_playPauseIcon?.Dispose();
		_titleFadePaint?.Dispose();
		_recordSheen?.Dispose();
		_recordLabel?.Dispose();
		_waveBuilder?.Dispose();
		if (_sparklines != null)
			foreach (var chart in _sparklines) chart.Dispose();
		ClearPhotoThumbnailCache();
		ClearWidgetSurfaceCache();
		ClearChromaImageCache();
		ResetDayClockResources(true);
		ResetTileCaches(true);
		if (_previousTrackPath.IsValueCreated)
		{
			_previousTrackPath.Value.Dispose();
		}
		if (_nextTrackPath.IsValueCreated)
		{
			_nextTrackPath.Value.Dispose();
		}
		_cameraFrameImage?.Dispose();
		_ownedArtwork?.Dispose();
		_ownedArtwork = null;
		_outgoingFlipArtwork?.Dispose();
		_outgoingFlipArtwork = null;
		_musicCardArtwork?.Dispose();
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
