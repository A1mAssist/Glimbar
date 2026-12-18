using System.Windows;
using System.Windows.Media;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ApplyProcessWindowIcons(Window window) => _windowIconService.ApplyProcessWindowIcons(window);
	private static ImageSource? GetApplicationIcon() => _windowIconService.GetApplicationIcon();
	private static FrameworkElement CreateGlimbarIconMask(GlimbarIcon icon, double size = 17.0, bool filled = false) =>
		_windowIconService.CreateGlimbarIconMask(icon, size, filled);
	private static ImageSource RenderGlimbarIcon(GlimbarIcon icon, double size, bool filled = false) =>
		_windowIconService.RenderGlimbarIcon(icon, size, filled);
	private static GlimbarIcon MapIconNameToGlimbarIcon(string iconName) =>
		_windowIconService.MapIconNameToGlimbarIcon(iconName);
}
