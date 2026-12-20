using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal static class TaskbarDesktopMinimizer
{
	private const int RestoreShowCommand = 4;

	private const int MinimizeShowCommand = 7;

	private const uint DwmCloakedAttribute = 14u;

	private const uint GwOwner = 4u;

	private const long WsExToolWindow = 0x80L;

	private const long WsExAppWindow = 0x40000L;

	private const long WsExNoActivate = 0x08000000L;

	private static readonly Dictionary<nint, uint> _minimizedWindows = new();

	private static readonly char[] WindowClassBuffer = new char[64];

	public static void ToggleDesktop()
	{
		try
		{
			List<(nint Handle, uint ProcessId)> windows = new();
			Win32NativeApi.EnumWindows((window, _) =>
			{
				if (TryGetToggleWindow(window, out uint processId))
				{
					windows.Add((window, processId));
				}
				return true;
			}, 0);
			if (windows.Count > 0)
			{
				MinimizeDesktop(windows);
			}
			else
			{
				RestoreDesktop();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: desktop toggle: " + exception.Message);
		}
	}

	private static bool TryGetToggleWindow(nint window, out uint processId)
	{
		processId = 0;
		bool visible = Win32NativeApi.IsWindowVisible(window);
		bool minimized = Win32NativeApi.IsIconic(window);
		if (Win32NativeApi.GetWindowThreadProcessId(window, out uint ownerProcessId) == 0
			|| ownerProcessId == 0 || ownerProcessId == (uint)Environment.ProcessId)
		{
			return false;
		}
		long extendedStyle = (long)Win32NativeApi.GetWindowLongPtr(window, -20);
		bool cloaked = Win32NativeApi.DwmGetWindowAttribute(window, DwmCloakedAttribute, out int cloakedValue, sizeof(int)) == 0 && cloakedValue != 0;
		bool hasOwner = Win32NativeApi.GetWindow(window, GwOwner) != 0;
		if (!IsToggleTarget(visible, minimized, cloaked, hasOwner, extendedStyle) || IsDesktopShellWindow(window))
		{
			return false;
		}
		processId = ownerProcessId;
		return true;
	}

	private static bool IsDesktopShellWindow(nint window)
	{
		int length = Win32NativeApi.GetClassName(window, WindowClassBuffer, WindowClassBuffer.Length);
		ReadOnlySpan<char> className = WindowClassBuffer.AsSpan(0, Math.Clamp(length, 0, WindowClassBuffer.Length));
		return className.SequenceEqual("Progman")
			|| className.SequenceEqual("WorkerW")
			|| className.SequenceEqual("Shell_TrayWnd")
			|| className.SequenceEqual("Shell_SecondaryTrayWnd")
			|| className.SequenceEqual("Windows.UI.Core.CoreWindow")
			|| className.SequenceEqual("ApplicationManager_DesktopShellWindow")
			|| className.SequenceEqual("XamlExplorerHostIslandWindow")
			|| className.SequenceEqual("ForegroundStaging");
	}

	private static void MinimizeDesktop(List<(nint Handle, uint ProcessId)> windows)
	{
		int putAway = 0;
		foreach ((nint handle, uint processId) in windows)
		{
			if (ShowWindowAsync(handle, MinimizeShowCommand))
			{
				_minimizedWindows[handle] = processId;
				putAway++;
			}
		}
		AppLogger.Log($"Taskbar: the desktop shows; {putAway} window(s) put away");
	}

	private static void RestoreDesktop()
	{
		int restored = 0;
		foreach (KeyValuePair<nint, uint> pair in _minimizedWindows)
		{
			if (!ShellWin32Interop.IsWindow(pair.Key))
			{
				continue;
			}
			if (Win32NativeApi.GetWindowThreadProcessId(pair.Key, out uint currentProcessId) == 0
				|| currentProcessId != pair.Value || !Win32NativeApi.IsIconic(pair.Key))
			{
				continue;
			}
			if (ShowWindowAsync(pair.Key, RestoreShowCommand))
			{
				restored++;
			}
		}
		_minimizedWindows.Clear();
		AppLogger.Log($"Taskbar: the desktop goes back; {restored} window(s) restored");
	}

	internal static bool IsToggleTarget(bool visible, bool minimized, bool cloaked, bool hasOwner, long extendedStyle)
	{
		if (!visible || minimized || cloaked)
		{
			return false;
		}
		bool appWindow = (extendedStyle & WsExAppWindow) != 0;
		if (hasOwner && !appWindow)
		{
			return false;
		}
		if ((extendedStyle & WsExToolWindow) != 0 && !appWindow)
		{
			return false;
		}
		return (extendedStyle & WsExNoActivate) == 0 || appWindow;
	}

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ShowWindowAsync(nint hwnd, int showCommand);
}
