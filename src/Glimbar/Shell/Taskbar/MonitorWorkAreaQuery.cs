using System;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal static class MonitorWorkAreaQuery
{
	private struct WorkAreaWindowPlacement
	{
		public uint _length;

		public uint _flags;

		public uint _showCommand;

		public PixelPoint _minPosition;

		public PixelPoint _maxPosition;

		public NativeRect _normalPosition;
	}

	private const uint RestoreToMaximized = 2;
	private const long ToolWindow = 0x80;

	public static (float Width, float Height) GetWorkAreaSize(nint hwnd, bool minimized = false)
	{
		if (minimized || Win32NativeApi.IsIconic(hwnd))
		{
			var restored = GetRestoredBounds(hwnd, sizeOnly: true);
			return (restored.Width, restored.Height);
		}
		if (TryGetFrame(hwnd, out var rect) || Win32NativeApi.GetWindowRect(hwnd, out rect))
			return (Math.Max(1, rect.Width), Math.Max(1, rect.Height));
		return default;
	}

	public static bool IsMinimizedOffscreen(nint hwnd) =>
		Win32NativeApi.IsIconic(hwnd) && (Win32NativeApi.GetWindowLongPtr(hwnd, -20) & ShellWin32Interop.WsExNoRedirectionBitmap) != 0;

	private static bool TryGetFrame(nint hwnd, out NativeRect frame) =>
		Win32NativeApi.DwmGetWindowAttributeRect(hwnd, ShellWin32Interop.DwmwaExtendedFrameBounds, out frame, Marshal.SizeOf<NativeRect>()) == 0
		&& frame.Width > 0 && frame.Height > 0;

	internal static SKRectI GetPeekBounds(nint hwnd, bool minimized, int sourceWidth, int sourceHeight)
	{
		if (minimized)
			return FitSource(GetRestoredBounds(hwnd, sizeOnly: false), sourceWidth, sourceHeight, restored: true,
				allowUpscale: false);
		if (!Win32NativeApi.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
			return default;
		// Some applications include invisible resize margins in their DWM surface, others do not.
		if ((sourceWidth != rect.Width || sourceHeight != rect.Height) && TryGetFrame(hwnd, out var frame)
			&& (sourceWidth == 0 || (sourceWidth == frame.Width && sourceHeight == frame.Height)))
			rect = frame;
		return FitSource(ToRect(rect), sourceWidth, sourceHeight, allowUpscale: false);
	}

	internal static SKRectI FitSource(SKRectI bounds, int width, int height, bool restored = false, bool allowUpscale = true)
	{
		if (width <= 0 || height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
			return bounds;
		int dx = bounds.Width - width, dy = bounds.Height - height;
		if (dx == 0 && dy == 0)
			return bounds;
		// Normal placement includes invisible resize margins. The bottom margin matches the sides;
		// a standard caption has no top margin, while custom frames can have one.
		if (restored && dx is >= 0 and <= DwmThumbnailSession.FrameSizeTolerance
			&& dy is >= 0 and <= DwmThumbnailSession.FrameSizeTolerance)
			return SKRectI.Create(bounds.Left + dx / 2, bounds.Top + Math.Max(0, dy - dx / 2), width, height);

		// A monitor or DPI change can leave the last DWM frame at the previous aspect ratio.
		double scale = Math.Min((double)bounds.Width / width, (double)bounds.Height / height);
		if (!allowUpscale)
			scale = Math.Min(1d, scale);
		int w = Math.Max(1, (int)Math.Round(width * scale));
		int h = Math.Max(1, (int)Math.Round(height * scale));
		return SKRectI.Create(bounds.Left + (bounds.Width - w) / 2, bounds.Top + (bounds.Height - h) / 2, w, h);
	}

	private static SKRectI GetRestoredBounds(nint hwnd, bool sizeOnly)
	{
		var placement = new WorkAreaWindowPlacement { _length = (uint)Marshal.SizeOf<WorkAreaWindowPlacement>() };
		if (!GetWindowPlacement(hwnd, ref placement))
			return default;
		var normal = ToRect(placement._normalPosition);
		bool maximized = (placement._flags & RestoreToMaximized) != 0;
		if (sizeOnly && !maximized)
			return normal;
		var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		if (!Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromWindow(hwnd, 2u), ref info))
			return normal;
		return RestoredBounds(normal, ToRect(info.Bounds), ToRect(info.WorkArea), maximized,
			(Win32NativeApi.GetWindowLongPtr(hwnd, -20) & ToolWindow) != 0);
	}

	internal static SKRectI RestoredBounds(SKRectI normal, SKRectI monitor, SKRectI work, bool maximized, bool toolWindow)
	{
		if (work.Width <= 0 || work.Height <= 0)
			return normal;
		if (maximized)
			return work;
		// WINDOWPLACEMENT uses workspace coordinates except for tool windows.
		if (!toolWindow)
			normal.Offset(work.Left - monitor.Left, work.Top - monitor.Top);
		if (SKRectI.Intersect(normal, monitor).IsEmpty)
			return SKRectI.Create(work.Left, work.Top, normal.Width, normal.Height);
		return normal;
	}

	private static SKRectI ToRect(NativeRect rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);

	[DllImport("user32.dll", EntryPoint = "GetWindowPlacement")]
	private static extern bool GetWindowPlacement(nint hwnd, ref WorkAreaWindowPlacement placement);
}
