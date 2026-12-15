using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public record struct PopupPlacement(PixelRect Rect, System.Windows.Point Origin);
}
