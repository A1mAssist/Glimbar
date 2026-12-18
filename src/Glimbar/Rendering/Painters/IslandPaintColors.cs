using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal static class IslandPaintColors
{
	internal static readonly SKColor SubtleWhite = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, 20);
	internal static readonly SKColor TranslucentWhite = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, 31);
	internal static readonly SKColor NightLightOrange = new(byte.MaxValue, 159, 10);
}
