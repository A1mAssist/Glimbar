using System.Windows;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void TryDragWindow(Window window) => _windowChromeService.TryDragWindow(window);
	private static bool UseNativeWindowFrame() => _windowChromeService.UseNativeWindowFrame();
	private static void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
		bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false) =>
		_windowChromeService.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
	internal static NativeRect ResizeFromEdge(NativeRect bounds, int edgeX, int edgeY, int dx, int dy, int minWidth, int minHeight) =>
		WindowChromeService.ResizeFromEdge(bounds, edgeX, edgeY, dx, dy, minWidth, minHeight);
	private static int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int valueSize) =>
		WindowChromeService.SetDwmAttribute(hwnd, attribute, ref value, valueSize);
}
