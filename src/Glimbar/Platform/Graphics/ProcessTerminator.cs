using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Glimbar.App;

namespace Glimbar.Platform.Graphics;

internal static class ProcessTerminator
{
	private delegate bool EnumChildWindowsProc(nint hwnd, nint lParam);

	private const string TaskbarDeveloperSettingsRegistryPath = "HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings";

	private static readonly HashSet<string> ProtectedProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"explorer",
		"ApplicationFrameHost",
		"dwm",
		"csrss",
		"winlogon",
		"ShellExperienceHost",
		"StartMenuExperienceHost",
		"SearchHost"
	};

	public static bool IsTaskbarEndTaskEnabled()
	{
		try
		{
			return Registry.GetValue(TaskbarDeveloperSettingsRegistryPath, "TaskbarEndTask", 0) is int enabled && enabled != 0;
		}
		catch (Exception exception) when (exception is SecurityException || exception is IOException || exception is UnauthorizedAccessException)
		{
			return false;
		}
	}

	public static int EndTasksForWindows(IEnumerable<nint> windowHandles)
	{
		int endedCount = 0;
		foreach (uint processId in (from ownerId in windowHandles.Select(ResolveWindowProcessId)
									where ownerId != 0
									select ownerId).Distinct())
		{
			if (TryEndTask(processId))
			{
				endedCount++;
			}
		}
		return endedCount;
	}

	private static bool TryEndTask(uint processId)
	{
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			string processName = process.ProcessName;
			if (process.Id == Environment.ProcessId || ProtectedProcessNames.Contains(processName))
			{
				AppLogger.Log("End task: " + processName + " is left running");
				return false;
			}
			process.Kill();
			AppLogger.Log("End task: " + processName + " ended");
			return true;
		}
		catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is Win32Exception || exception is NotSupportedException)
		{
			AppLogger.Log($"End task: process {processId} could not be ended: {exception.Message}");
			return false;
		}
	}

	private static uint ResolveWindowProcessId(nint hwnd)
	{
		GetWindowThreadProcessId(hwnd, out var hostProcessId);
		if (hostProcessId == 0 || !IsApplicationFrameHost(hostProcessId))
		{
			return hostProcessId;
		}
		uint childProcessId = 0u;
		EnumChildWindows(hwnd, (nint childWindow, nint lParam) =>
		{
			GetWindowThreadProcessId(childWindow, out var processId);
			if (processId != 0 && processId != hostProcessId)
			{
				childProcessId = processId;
				return false;
			}
			return true;
		}, 0);
		return childProcessId;
	}

	private static bool IsApplicationFrameHost(uint processId)
	{
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			return string.Equals(process.ProcessName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);
		}
		catch (ArgumentException)
		{
			return false;
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "EnumChildWindows")]
	private static extern bool EnumChildWindows(nint parentHwnd, EnumChildWindowsProc callback, nint lParam);
}
