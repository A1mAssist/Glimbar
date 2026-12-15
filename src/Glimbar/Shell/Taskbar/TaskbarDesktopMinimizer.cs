using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal static class TaskbarDesktopMinimizer
{
	private const int _restoreShowCommand = 4;

	private const int _minimizeShowCommand = 7;

	private static readonly List<nint> _minimizedWindows = new List<nint>();

	public static void MinimizeFullscreenWindows(IEnumerable<TaskWindow> windows)
	{
		if (TopmostWindowPlacement.HasNonDesktopWindowBelowDesktop())
		{
			foreach (nint restoredWindow in _minimizedWindows)
			{
				if (Win32NativeApi.IsIconic(restoredWindow))
				{
					ShowWindowAsync(restoredWindow, 4);
				}
			}
			_minimizedWindows.Clear();
		}
		else
		{
			_minimizedWindows.Clear();
			foreach (nint windowHandle in windows.Select((TaskWindow window) => window.Handle).Distinct())
			{
				if (ShouldMinimize(windowHandle) && ShowWindowAsync(windowHandle, 7))
				{
					_minimizedWindows.Add(windowHandle);
				}
			}
			if (_minimizedWindows.Count > 0)
			{
				AppLogger.Log($"Taskbar: the desktop shows; {_minimizedWindows.Count} fullscreen window(s) with no minimize button minimized first");
			}
		}
		ShellPanelLauncher.ToggleDesktop();
	}

	private static bool ShouldMinimize(nint hwnd)
	{
		if (!Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd) || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return false;
		}
		if (!WindowStyleFlags.CanMinimizeWindow(Win32NativeApi.GetWindowLongPtr(hwnd, -16)))
		{
			return false;
		}
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromWindow(hwnd, 2u), ref monitorInfo))
		{
			return WindowStyleFlags.IsWindowWithinBounds(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, monitorInfo.Bounds.Left, monitorInfo.Bounds.Top, monitorInfo.Bounds.Right, monitorInfo.Bounds.Bottom);
		}
		return false;
	}

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ShowWindowAsync(nint hwnd, int showCommand);
}
