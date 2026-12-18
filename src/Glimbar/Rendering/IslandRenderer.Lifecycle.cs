using System.Threading.Tasks;
using Glimbar.Rendering.Painters;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	internal IslandRenderer CreateWarmUpRenderer()
	{
		IslandRenderer islandRenderer = new IslandRenderer(_metrics);
		islandRenderer.Theme = Theme;
		islandRenderer.HighContrast = HighContrast;
		islandRenderer.ReduceMotion = ReduceMotion;
		islandRenderer.UseCpuChroma = UseCpuChroma;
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
		_painters.DisposeResources();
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
		ResetGlassSurfaceShader();
		_glassHighlightShader?.Dispose();
		_islandPath?.Dispose();
		_innerEdgePath?.Dispose();
		_garlandWirePath?.Dispose();
		_garlandWirePath = null;
		_garlandSnowGeometry?.Dispose();
		_garlandSnowGeometry = null;
		_garlandCornerSnowGeometry?.Dispose();
		_garlandCornerSnowGeometry = null;
		_artworkSnapshot?.Dispose();
		_artworkSnapshot = null;
		_artworkSnapshotKey = null;
		_artworkSnapshotPendingKey = null;
		_companionPath?.Dispose();
		_companionPath = null;
		_companionEdgePath?.Dispose();
		_companionEdgePath = null;
		DisposeAlbumBackdropResources();
		_transportPaint?.Dispose();
		_playPauseIcon?.Dispose();
		_titleFadePaint?.Dispose();
		_titleFadeShader?.Dispose();
		_titleFadeShader = null;
		_recordSheen?.Dispose();
		_recordLabel?.Dispose();
		_wavePath?.Dispose();
		DisposePetSpritePaths();
		if (_sparklines != null)
			foreach (var chart in _sparklines) chart.Dispose();
		ClearPhotoThumbnailCache();
		ClearWidgetSurfaceCache();
		ClearChromaImageCache();
		DisposeChromaCpuSurface();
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
