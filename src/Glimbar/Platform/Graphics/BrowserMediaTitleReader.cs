using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class BrowserMediaTitleReader
{
	private static readonly string[] _browserProcessNames = new string[9]
	{
		"chrome.exe",
		"msedge.exe",
		"firefox.exe",
		"brave.exe",
		"opera.exe",
		"vivaldi.exe",
		"arc.exe",
		"zen.exe",
		"browser.exe"
	};

	public static IReadOnlyList<string> GetVisibleBrowserWindowTitles()
	{
		List<string> titles = new List<string>();
		try
		{
			StringBuilder titleBuffer = new StringBuilder(512);
			Win32NativeApi.EnumWindows((nint hwnd, nint lParam) =>
			{
				if (!Win32NativeApi.IsWindowVisible(hwnd))
				{
					return true;
				}
				titleBuffer.Clear();
				if (WindowTitleReader.Read(hwnd, titleBuffer) <= 0)
				{
					return true;
				}
				Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId);
				string fileName = Path.GetFileName(GameProcessDetector.QueryProcessImagePath((int)processId));
				if (_browserProcessNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
				{
					titles.Add(titleBuffer.ToString());
				}
				return true;
			}, 0);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Browser windows: " + exception.Message);
		}
		return titles;
	}
}
