using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private sealed class GlyphAtlasEntry(SKImage image, int offsetX, int offsetY)
	{
		public SKImage Image { get; } = image;
		public int OffsetX { get; } = offsetX;
		public int OffsetY { get; } = offsetY;
		public long LastUsedFrame { get; set; }
	}
}
