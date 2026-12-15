using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ResizeAndCenterWindow(Window window, PixelRect bounds, Action onDone)
	{
		int[]? snapshot = CaptureWindowPixels(window, bounds);
		if (snapshot == null)
		{
			onDone();
			return;
		}
		SetWindowTransitionsEnabled(window, true);
		onDone();
		UpdateLayeredWindowPixels(window, snapshot, bounds.Width, bounds.Height);
		DwmFlush();
		DwmFlush();
		SetWindowTransitionsEnabled(window, false);
	}

	private static void SetWindowDarkMode(Window window, bool isDark)
	{
		if (UseNativeWindowFrame())
		{
			int lightFrameValue = ((!isDark) ? 1 : 0);
			DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 3, ref lightFrameValue, 4);
		}
	}

	private static void ForceSoftwareRendering(Window window)
	{
		HwndTarget? hwndTarget = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.CompositionTarget;
		if (hwndTarget != null)
		{
			hwndTarget.RenderMode = RenderMode.SoftwareOnly;
		}
	}

	private static void SetWindowTransitionsEnabled(Window window, bool enabled)
	{
		int transitionsValue = (enabled ? 1 : 0);
		DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 13, ref transitionsValue, 4);
	}

	private static int[]? CaptureWindowPixels(Window window, PixelRect bounds)
	{
		if (!UseNativeWindowFrame() || bounds.Width is <= 0 or > 4096 || bounds.Height is <= 0 or > 4096 ||
			window.ActualWidth <= 0 || window.ActualHeight <= 0)
			return null;

		try
		{
			var target = new RenderTargetBitmap(bounds.Width, bounds.Height,
				96.0 * bounds.Width / window.ActualWidth, 96.0 * bounds.Height / window.ActualHeight, PixelFormats.Pbgra32);
			target.Render(window);
			var pixels = new int[bounds.Width * bounds.Height];
			target.CopyPixels(pixels, bounds.Width * 4, 0);
			return pixels;
		}
		catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException or OutOfMemoryException)
		{
			AppLogger.Log("Pop-up: its first picture could not be drawn: " + exception.Message);
			return null;
		}
	}

	private static void UpdateLayeredWindowPixels(Window window, int[] pixels, int width, int height)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		nint dc = GetDC(handle);
		if (dc == 0)
		{
			return;
		}
		try
		{
			SetLayout(dc, 0u);
			LayeredWindowBitmapInfo bitmapInfo = new LayeredWindowBitmapInfo
			{
				Size = (uint)Marshal.SizeOf<LayeredWindowBitmapInfo>(),
				Width = width,
				Height = -height,
				Planes = 1,
				BitCount = 32
			};
			int value = SetDIBitsToDevice(dc, 0, 0, (uint)width, (uint)height, 0, 0, 0u, (uint)height, pixels, ref bitmapInfo, 0u);
			GdiFlush();
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Pop-up: its first picture, {width}x{height}, put in ({value} lines, region {GetClipBox(dc, out var clip)} at {clip.Left},{clip.Top} to {clip.Right},{clip.Bottom})");
			}
		}
		finally
		{
			ReleaseDC(handle, dc);
		}
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmFlush")]
	private static extern int DwmFlush();

	[DllImport("user32.dll", EntryPoint = "GetDC")]
	private static extern nint GetDC(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
	private static extern int ReleaseDC(nint hWnd, nint hdc);

	[DllImport("gdi32.dll", EntryPoint = "SetLayout")]
	private static extern uint SetLayout(nint hdc, uint layout);

	[DllImport("gdi32.dll", EntryPoint = "GdiFlush")]
	private static extern bool GdiFlush();

	[DllImport("gdi32.dll", EntryPoint = "GetClipBox")]
	private static extern int GetClipBox(nint hdc, out NativeRect rect);

	[DllImport("gdi32.dll", EntryPoint = "SetDIBitsToDevice")]
	private static extern int SetDIBitsToDevice(nint hdc, int xDest, int yDest, uint width, uint height, int xSrc, int ySrc, uint startScan, uint scanLines, [In] int[] bits, ref LayeredWindowBitmapInfo bitmapInfo, uint usage);
}
