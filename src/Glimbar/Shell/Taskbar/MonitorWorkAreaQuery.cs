using System;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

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

	private const int _extendedFrameBoundsAttribute = 9;

	private const uint _restoreToMaximizedFlag = 2u;

	public static (float Width, float Height) GetWorkAreaSize(nint hwnd, bool minimized = false)
	{
		if (minimized || Win32NativeApi.IsIconic(hwnd))
		{
			return GetMinimizedWindowSize(hwnd);
		}
		if (DwmGetWindowAttribute(hwnd, _extendedFrameBoundsAttribute, out var bounds, Marshal.SizeOf<NativeRect>()) == 0 && bounds.Width > 0 && bounds.Height > 0)
		{
			return (Width: bounds.Width, Height: bounds.Height);
		}
		if (!Win32NativeApi.GetWindowRect(hwnd, out NativeRect windowBounds))
		{
			return (Width: 0f, Height: 0f);
		}
		return (Width: Math.Max(1, windowBounds.Width), Height: Math.Max(1, windowBounds.Height));
	}

	public static bool IsMinimizedOffscreen(nint hwnd)
	{
		if (Win32NativeApi.IsIconic(hwnd))
		{
			return ((ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20) & 0x200000uL) != 0;
		}
		return false;
	}

	private static (float Width, float Height) GetMinimizedWindowSize(nint hwnd)
	{
		var placement = new WorkAreaWindowPlacement
		{
			_length = (uint)Marshal.SizeOf<WorkAreaWindowPlacement>()
		};
		if (!GetWindowPlacement(hwnd, ref placement))
		{
			return (Width: 0f, Height: 0f);
		}
		if ((placement._flags & _restoreToMaximizedFlag) != 0)
		{
			MonitorInfo monitorInfo = new MonitorInfo
			{
				Size = (uint)Marshal.SizeOf<MonitorInfo>()
			};
			if (Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromWindow(hwnd, 2u), ref monitorInfo) && monitorInfo.WorkArea.Width > 0)
			{
				return (Width: monitorInfo.WorkArea.Width, Height: monitorInfo.WorkArea.Height);
			}
		}
		return (Width: Math.Max(1, placement._normalPosition.Width), Height: Math.Max(1, placement._normalPosition.Height));
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowPlacement")]
	private static extern bool GetWindowPlacement(nint hwnd, ref WorkAreaWindowPlacement placement);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect value, int valueSize);
}
