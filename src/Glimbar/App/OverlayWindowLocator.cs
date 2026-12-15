using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal static class OverlayWindowLocator
{
	private static readonly string[] IgnoredOverlayClasses = new string[3]
	{
		"CEF-OSC-WIDGET",
		"DiscordOverlay",
		"XboxGameBarOverlay"
	};

	public static IReadOnlyList<ScreenRect> GetScreens()
	{
		List<ScreenRect> monitorBounds = new List<ScreenRect>();
		Win32NativeApi.EnumDisplayMonitors(0, 0, delegate (nint monitorHandle, nint deviceContext, ref NativeRect clipRect, nint callbackData)
		{
			MonitorInfo monitorInfo = new MonitorInfo
			{
				Size = (uint)Marshal.SizeOf<MonitorInfo>()
			};
			if (Win32NativeApi.GetMonitorInfo(monitorHandle, ref monitorInfo))
			{
				monitorBounds.Add(new ScreenRect(monitorInfo.Bounds.Left, monitorInfo.Bounds.Top, monitorInfo.Bounds.Right, monitorInfo.Bounds.Bottom));
			}
			return true;
		}, 0);
		return monitorBounds;
	}

	public static ScreenRect GetVirtualBounds(IReadOnlyList<ScreenRect> screens)
	{
		if (screens.Count != 0)
		{
			return new ScreenRect(screens.Min((ScreenRect minLeftRect) => minLeftRect.Left), screens.Min((ScreenRect minTopRect) => minTopRect.Top), screens.Max((ScreenRect maxRightRect) => maxRightRect.Right), screens.Max((ScreenRect maxBottomRect) => maxBottomRect.Bottom));
		}
		return default;
	}

	public static bool HasVisibleDesktop(IReadOnlyList<ScreenRect> screens)
	{
		List<ScreenRect> occluders = GetOccludingWindowRects(0u);
		return screens.Any((ScreenRect screenRect) => WindowOcclusion.HasVisibleArea(screenRect, occluders));
	}

	public static string DescribeOccludingWindows(int maxWindows = 3)
	{
		List<(nint, string, ScreenRect)> list = EnumerateOccludingWindows(0u);
		if (list.Count == 0)
		{
			return "no window found";
		}
		IEnumerable<string> values = list.OrderByDescending(((nint Hwnd, string Class, ScreenRect Rect) window) => (long)window.Rect.Width * (long)window.Rect.Height).Take(maxWindows).Select(((nint Hwnd, string Class, ScreenRect Rect) occludingWindow) =>
		{
			return $"{GetProcessName(occludingWindow.Hwnd)} ({occludingWindow.Class}) {occludingWindow.Rect.Width}x{occludingWindow.Rect.Height} at {occludingWindow.Rect.Left},{occludingWindow.Rect.Top}";
		});
		string text = string.Join("; ", values);
		string omittedSummary;
		if (list.Count <= maxWindows)
		{
			omittedSummary = "";
		}
		else
		{
			omittedSummary = $"; and {list.Count - maxWindows} smaller";
		}
		return text + omittedSummary;
	}

	private static string GetProcessName(nint windowHandle)
	{
		if (Win32NativeApi.GetWindowThreadProcessId(windowHandle, out var processId) == 0)
		{
			return "?";
		}
		string text = GameProcessDetector.QueryProcessImagePath((int)processId);
		if (text.Length != 0)
		{
			return Path.GetFileNameWithoutExtension(text);
		}
		return "?";
	}

	public static bool IsPointUncovered(int x, int y)
	{
		return !GetOccludingWindowRects((uint)Environment.ProcessId).Any((ScreenRect screenRect) => x >= screenRect.Left && x < screenRect.Right && y >= screenRect.Top && y < screenRect.Bottom);
	}

	public static bool IsRectUncovered(int left, int top, int width, int height)
	{
		return !GetOccludingWindowRects((uint)Environment.ProcessId).Any((ScreenRect screenRect) => screenRect.Left < left + width && screenRect.Right > left && screenRect.Top < top + height && screenRect.Bottom > top);
	}

	private static List<ScreenRect> GetOccludingWindowRects(uint excludeProcessId = 0u)
	{
		return EnumerateOccludingWindows(excludeProcessId).ConvertAll(((nint Hwnd, string Class, ScreenRect Rect) window) => window.Rect);
	}

	private static List<(nint Hwnd, string Class, ScreenRect Rect)> EnumerateOccludingWindows(uint excludeProcessId)
	{
		List<(nint Hwnd, string Class, ScreenRect Rect)> windows = new List<(nint, string, ScreenRect)>();
		char[] classBuffer = new char[64];
		Win32NativeApi.EnumWindows((nint windowHandle, nint _) =>
		{
			int classLength = Win32NativeApi.GetClassName(windowHandle, classBuffer, classBuffer.Length);
			string windowClass = new string(classBuffer, 0, Math.Max(0, classLength));
			if (windowClass == "Progman")
			{
				return false;
			}
			if (windowClass == "WorkerW" || !Win32NativeApi.IsWindowVisible(windowHandle) || Win32NativeApi.IsIconic(windowHandle))
			{
				return true;
			}
			if (Win32NativeApi.DwmGetWindowAttribute(windowHandle, 14u, out var cloaked, 4) == 0 && cloaked != 0)
			{
				return true;
			}
			if (((int)Win32NativeApi.GetWindowLongPtr(windowHandle, -20) & 0x20) != 0 || IgnoredOverlayClasses.Contains(windowClass))
			{
				return true;
			}
			if (excludeProcessId != 0 && Win32NativeApi.GetWindowThreadProcessId(windowHandle, out var processId) != 0 && processId == excludeProcessId)
			{
				return true;
			}
			if (ShellWin32Interop.DwmGetWindowAttribute(windowHandle, 9u, out var bounds, Marshal.SizeOf<NativeRect>()) != 0)
			{
				return true;
			}
			if (bounds.Width > 0 && bounds.Height > 0)
			{
				windows.Add((windowHandle, windowClass, new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)));
			}
			return true;
		}, 0);
		return windows;
	}
}
