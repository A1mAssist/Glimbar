using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class AgentWindowActivator
{
	private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

	private const int MaxAncestorCount = 12;

	private const uint GetOwner = 4u;

	private const int ShowRestore = 9;

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	private static extern nint GetWindow(nint windowHandle, uint command);

	[DllImport("user32.dll", EntryPoint = "IsIconic")]
	private static extern bool IsIconic(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ShowWindow")]
	private static extern bool ShowWindow(nint hwnd, int command);

	[DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
	private static extern bool SetForegroundWindow(nint hwnd);

	public static bool TryActivateAppWindow(int processId)
	{
		try
		{
			nint hwnd = FindAppWindow(processId);
			if (hwnd == 0)
			{
				return false;
			}
			if (IsIconic(hwnd))
			{
				ShowWindow(hwnd, ShowRestore);
			}
			return SetForegroundWindow(hwnd);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Agent terminal: " + exception.Message);
			return false;
		}
	}

	public static string GetAppDisplayName(int processId)
	{
		try
		{
			nint hwnd = FindAppWindow(processId);
			if (hwnd == 0)
			{
				return "";
			}
			GetWindowThreadProcessId(hwnd, out var windowProcessId);
			using Process process = Process.GetProcessById((int)windowProcessId);
			if (process.ProcessName.Equals("conhost", StringComparison.OrdinalIgnoreCase))
			{
				return "";
			}
			string? path = process.MainModule?.FileName;
			var version = path is null ? null : FileVersionInfo.GetVersionInfo(path);
			if (version?.FileDescription is { Length: > 0 } description)
				return description.Trim();
			return (version?.ProductName is { Length: > 0 } product ? product : process.ProcessName).Trim();
		}
		catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is Win32Exception || exception is IOException)
		{
			AppLogger.Log("Agent app: " + exception.Message);
			return "";
		}
	}

	private static nint FindAppWindow(int processId)
	{
		var processes = ProcessSnapshot.ReadProcessTable();
		var windows = GetVisibleWindows();
		for (int index = 0; index < MaxAncestorCount; index++)
		{
			if (processId <= 4)
			{
				break;
			}
			if (windows.TryGetValue(processId, out var hwnd))
			{
				return hwnd;
			}
			foreach (var (childId, child) in processes)
			{
				if (child.Parent == processId && child.Exe.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)
					&& windows.TryGetValue(childId, out var consoleWindow))
				{
					return consoleWindow;
				}
			}
			if (!processes.TryGetValue(processId, out var process) || process.Parent == processId)
			{
				break;
			}
			processId = process.Parent;
		}
		return 0;
	}

	private static Dictionary<int, nint> GetVisibleWindows()
	{
		Dictionary<int, nint> windows = new Dictionary<int, nint>();
		EnumWindows((nint hwnd, nint lParam) =>
		{
			if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GetOwner) != 0)
			{
				return true;
			}
			GetWindowThreadProcessId(hwnd, out var key);
			windows.TryAdd((int)key, hwnd);
			return true;
		}, 0);
		return windows;
	}
}
