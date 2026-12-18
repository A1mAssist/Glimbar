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
		DisposeChromaCpuSurface();
	}
}
