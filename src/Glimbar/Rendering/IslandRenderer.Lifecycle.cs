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
		_companionPath?.Dispose();
		_companionPath = null;
		_companionEdgePath?.Dispose();
		_companionEdgePath = null;
		DisposeSharedBackdropResources();
		_wavePath?.Dispose();
		ClearWidgetSurfaceCache();
		ClearChromaImageCache();
		DisposeChromaCpuSurface();
		ResetTileCaches(true);
	}

	private void DisposeSharedBackdropResources()
	{
		_tabStripSnapshot?.Dispose();
		_tabStripSnapshot = null;
		_tabStripSnapshotKey = null;
		_widgetFlowPaint?.Dispose();
		_widgetFlowSurfacePaint?.Dispose();
		_widgetFlowSurface?.Dispose();
		_widgetAcrylicPaint?.Dispose();
		_widgetAcrylicFilter?.Dispose();
		_imagePathPaint?.Dispose();
		_shelfPreviewBuilder?.Dispose();
		_shelfEmptyDashEffect?.Dispose();
		_shelfEmptyDashEffect = null;
		_shelfDropDashEffect?.Dispose();
		_shelfDropDashEffect = null;
		_waveStrokePaint?.Dispose();
		_waveStrokePaint = null;
		_waveStrokeUniforms?.Dispose();
		_waveStrokeUniforms = null;
		DisposePeachGlowShaders();
		ClearNoticeIconGradientShaders();
		ClearShelfPreviewShaders();
		ClearCometGradientShader();
	}
}
