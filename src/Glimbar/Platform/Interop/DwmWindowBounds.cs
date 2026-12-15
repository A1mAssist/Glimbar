using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal static class DwmWindowBounds
{
	private const long Transparent = 32L;

	private const long ToolWindow = 128L;

	private const long NoActivate = 134217728L;

	private const uint ExtendedFrameBounds = 9u;

	public static bool IsMonitorCoveringOverlay(nint hwnd, long extendedStyle, NativeRect bounds)
	{
		if ((extendedStyle & 0x80000) == 0L || (extendedStyle & ToolWindow) == 0L)
		{
			return false;
		}
		if ((extendedStyle & (NoActivate | Transparent)) == 0L)
		{
			return false;
		}
		nint monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = (bounds.Left + bounds.Right) / 2,
			Y = (bounds.Top + bounds.Bottom) / 2
		}, 2u);
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (monitor == 0 || !Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo))
		{
			return false;
		}
		NativeRect monitorBounds = monitorInfo.Bounds;
		if (bounds.Left <= monitorBounds.Left + 2 && bounds.Top <= monitorBounds.Top + 2 && bounds.Right >= monitorBounds.Right - 2)
		{
			return bounds.Bottom >= monitorBounds.Bottom - 2;
		}
		return false;
	}

	public static bool IsFullScreenLayeredOverlay(nint hwnd)
	{
		long extendedStyle = Win32NativeApi.GetWindowLongPtr(hwnd, -20);
		if ((extendedStyle & 0x80000) == 0L)
		{
			return false;
		}
		if (DwmGetWindowAttribute(hwnd, ExtendedFrameBounds, out var bounds, Marshal.SizeOf<NativeRect>()) != 0 && !Win32NativeApi.GetWindowRect(hwnd, out bounds))
		{
			return false;
		}
		return IsMonitorCoveringOverlay(hwnd, extendedStyle, bounds);
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out NativeRect value, int valueSize);
}
