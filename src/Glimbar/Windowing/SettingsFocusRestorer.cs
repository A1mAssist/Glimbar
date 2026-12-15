using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static class SettingsFocusRestorer
{
	private const uint NextWindow = 2;

	private const int CloakedAttribute = 14;

	private const int MaxWindows = 400;

	public static void RestoreFocus(nint hWnd)
	{
		if (hWnd != 0 && Win32NativeApi.GetForegroundWindow() == hWnd)
		{
			nint candidate = WindowHandlePicker.FindTargetHandle(EnumerateWindowsBehind(hWnd));
			if (candidate != 0 && !Win32NativeApi.SetForegroundWindow(candidate))
			{
				AppLogger.Log("Settings closed: the window under it could not be brought forward");
			}
		}
	}

	private static IEnumerable<WindowLook> EnumerateWindowsBehind(nint hWnd)
	{
		nint candidate = Win32NativeApi.GetWindow(hWnd, NextWindow);
		int count = 0;
		while (candidate != 0 && count < MaxWindows)
		{
			yield return DescribeWindow(candidate);
			count++;
			candidate = Win32NativeApi.GetWindow(candidate, NextWindow);
		}
	}

	private static WindowLook DescribeWindow(nint hWnd)
	{
		// Never send a synchronous title request while the overlay or shell may be waiting for us.
		if (Win32NativeApi.GetWindowThreadProcessId(hWnd, out var processId) == 0)
			return default;
		if (processId == Environment.ProcessId)
			return new WindowLook { Handle = hWnd, Own = true };
		if (!Win32NativeApi.IsWindowVisible(hWnd) || Win32NativeApi.IsIconic(hWnd))
			return default;
		long styles = Win32NativeApi.GetWindowLongPtr(hWnd, -20);
		return new WindowLook(hWnd, Own: false, Visible: true, Minimized: false,
			Cloaked: DwmGetWindowAttribute(hWnd, CloakedAttribute, out int cloaked, 4) == 0 && cloaked != 0,
			Tool: (styles & 0x80) != 0, NeverActive: (styles & 0x8000000) != 0, Titled: WindowTitleReader.Read(hWnd, new char[3]) > 0);
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint hWnd, int attribute, out int value, int size);
}
