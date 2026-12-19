using Glimbar.Rendering.Painters;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

internal static class CompactMediaMeasurements
{
	internal static float MeasureCompactMediaWidth(this IslandRenderer renderer, MediaSnapshot media) =>
		MediaPainter.MeasureCompactPillWidth((IIslandPaintContext)renderer, media);
}
