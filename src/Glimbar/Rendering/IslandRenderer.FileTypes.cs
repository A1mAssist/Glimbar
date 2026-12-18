using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static GlimbarIcon GetFileTypeIcon(ShelfItem item) => IslandFileTypeStyles.GetIcon(item);

	private static (SKColor From, SKColor To) GetFileTypeGradient(ShelfItem item) => IslandFileTypeStyles.GetGradient(item);
}
