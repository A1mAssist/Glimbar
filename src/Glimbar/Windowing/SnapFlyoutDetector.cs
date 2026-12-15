namespace Glimbar.Windowing;

// Dragging a window to the top edge brings up Windows 11's snap overlay. It is drawn by a click-through,
// always-on-top window of the shell's XAML host that covers the top of the screen, right where the island
// lives. It is not a foreground window, so it has to be looked up by class and tested against the island.
internal static class SnapFlyoutDetector
{
	private const string HostClass = "XamlExplorerHostIslandWindow";
	private const uint DwmCloaked = 14;
	private const nint TransparentStyle = 0x20;

	public static bool Overlaps(NativeRect islandBounds)
	{
		for (nint window = 0; (window = Win32NativeApi.FindWindowEx(0, window, HostClass, null)) != 0;)
		{
			if (Win32NativeApi.IsWindowVisible(window) && !IsCloaked(window)
				&& (Win32NativeApi.GetWindowLongPtr(window, -20) & TransparentStyle) != 0
				&& Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
				&& Overlaps(bounds, islandBounds))
			{
				return true;
			}
		}
		return false;
	}

	// The wheel hook runs before the island hides itself, so it asks this directly.
	public static bool ContainsPoint(int x, int y)
	{
		for (nint window = 0; (window = Win32NativeApi.FindWindowEx(0, window, HostClass, null)) != 0;)
		{
			if (Win32NativeApi.IsWindowVisible(window) && !IsCloaked(window)
				&& (Win32NativeApi.GetWindowLongPtr(window, -20) & TransparentStyle) != 0
				&& Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
				&& bounds.ContainsPoint(x, y))
			{
				return true;
			}
		}
		return false;
	}

	internal static bool Overlaps(NativeRect flyout, NativeRect island)
	{
		if (flyout.Width <= 0 || flyout.Height <= 0 || island.Width <= 0 || island.Height <= 0)
		{
			return false;
		}
		return flyout.Left < island.Right && flyout.Right > island.Left
			&& flyout.Top < island.Bottom && flyout.Bottom > island.Top;
	}

	private static bool IsCloaked(nint window)
	{
		return Win32NativeApi.DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
	}
}
