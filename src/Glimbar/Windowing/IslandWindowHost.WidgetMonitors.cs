using System;
using System.Windows;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static double GetSystemDpiScale()
	{
		nint primary = Win32NativeApi.MonitorFromPoint(default(PixelPoint), 1u);
		if (primary == 0 || Win32NativeApi.GetDpiForMonitor(primary, 0, out var dpi, out _) != 0 || dpi == 0)
		{
			return 1.0;
		}
		return dpi / 96.0;
	}

	private static void MoveWindowToPixels(Window window, double left, double top)
	{
		nint handle = new WindowInteropHelper(window).EnsureHandle();
		double scale = GetSystemDpiScale();
		Win32NativeApi.SetWindowPos(handle, 0, (int)Math.Round(left * scale), (int)Math.Round(top * scale), 0, 0, 21u);
	}

	private static (double X, double Y) GetWindowPosition(Window window)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out var bounds))
		{
			return (X: window.Left, Y: window.Top);
		}
		double scale = GetSystemDpiScale();
		return (bounds.Left / scale, bounds.Top / scale);
	}

	public static double GetDpiScaleInverse()
	{
		return 1.0 / GetSystemDpiScale();
	}

	public static nint GetMonitorHandleAt(double x, double y)
	{
		double scale = GetSystemDpiScale();
		return Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = (int)Math.Round(x * scale) + 1,
			Y = (int)Math.Round(y * scale) + 1
		}, 2u);
	}

	public static nint GetWidgetMonitor(DesktopWidget widget)
	{
		if (!TryGetTileOrigin(widget.Tile, out var origin))
		{
			return GetMonitorHandleAt(widget.X, widget.Y);
		}
		return Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = origin.X + 1,
			Y = origin.Y + 1
		}, 2u);
	}
}
