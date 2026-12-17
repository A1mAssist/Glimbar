using System;
using System.Windows;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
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

	internal static double GetSystemDpiScaleValue() => GetSystemDpiScale();

	internal static double GetMonitorDpiScale(nint monitor)
	{
		if (monitor != 0 && Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0)
			return dpi / 96.0;
		return GetSystemDpiScale();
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

	internal static nint GetPrimaryMonitorHandle() =>
		Win32NativeApi.MonitorFromPoint(default(PixelPoint), 1u);

	internal static bool TryGetMonitorWorkAreaDip(nint monitor, out WidgetRect area, out NativeRect pixels)
	{
		area = default;
		pixels = default;
		var info = new MonitorInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
		if (monitor == 0 || !Win32NativeApi.GetMonitorInfo(monitor, ref info))
			return false;
		pixels = info.WorkArea;
		double scale = GetSystemDpiScale();
		area = new WidgetRect(pixels.Left / scale, pixels.Top / scale, pixels.Width / scale, pixels.Height / scale);
		return true;
	}

	internal static bool TryGetMonitorWorkAreaDip(nint monitor, out WidgetRect area) =>
		TryGetMonitorWorkAreaDip(monitor, out area, out _);

	internal static bool TryGetPrimaryWorkAreaDip(out WidgetRect area)
	{
		nint primary = GetPrimaryMonitorHandle();
		if (TryGetMonitorWorkAreaDip(primary, out area))
			return true;
		area = new WidgetRect(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Top,
			SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
		return false;
	}

	internal static bool TryGetTileRectDip(string tile, out WidgetRect rect)
	{
		rect = default;
		if (!TryGetTileBounds(tile, out NativeRect bounds))
			return false;
		double scale = GetSystemDpiScale();
		rect = new WidgetRect(bounds.Left / scale, bounds.Top / scale, bounds.Width / scale, bounds.Height / scale);
		return true;
	}

	internal static bool TryGetWidgetWorkAreaDip(string tile, out WidgetRect area)
	{
		area = default;
		nint handle = 0;
		if (_widgetWindows.TryGetValue(tile, out Window? window))
			handle = new WindowInteropHelper(window).Handle;
		NativeRect bounds = default;
		if (handle == 0 && !TryGetTileBounds(tile, out bounds))
			return false;
		nint monitor = handle != 0
			? Win32NativeApi.MonitorFromWindow(handle, Win32NativeApi.MonitorDefaultToNearest)
			: Win32NativeApi.MonitorFromPoint(new PixelPoint
			{
				X = bounds.Left + bounds.Width / 2,
				Y = bounds.Top + bounds.Height / 2
			}, Win32NativeApi.MonitorDefaultToNearest);
		return TryGetMonitorWorkAreaDip(monitor, out area);
	}

	internal static (double Width, double Height) GetNominalWidgetSize(WidgetTiles tile, string? clockStyle = null,
		int? sizePercent = null, int dayClockSize = WidgetSizeRules.DefaultTileSize)
	{
		WidgetTiles display = WidgetTypeRules.ForDisplay(tile, clockStyle);
		int size = WidgetSizeRules.ResolveSize(display, sizePercent, dayClockSize);
		return WidgetLayoutEngine.EstimateSize(display, size, dayClockSize);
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
