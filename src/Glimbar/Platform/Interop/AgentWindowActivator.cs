using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal static class AgentWindowActivator
{
	private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

	private const int MaxAncestorCount = 12;

	private const uint GetOwner = 4u;

	private const int ExtendedStyle = -20;

	private const long ToolWindowStyle = 0x80L;

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	private static extern nint GetWindow(nint windowHandle, uint command);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
	private static extern int GetWindowTextLength(nint hwnd);

	public static bool TryActivateAppWindow(int processId) => TryActivateAppWindow(processId, null);

	public static bool TryActivateAppWindow(int? processId, AgentKind? agentKind)
	{
		try
		{
			nint hwnd = FindAppWindow(processId, agentKind);
			if (hwnd == 0)
			{
				return false;
			}
			TaskbarActivator.ActivateWindow(hwnd);
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Agent window: " + exception.Message);
			return false;
		}
	}

	public static string GetAppDisplayName(int processId, AgentKind? agentKind = null)
	{
		try
		{
			nint hwnd = FindAppWindow(processId, agentKind);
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

	private static nint FindAppWindow(int? processId, AgentKind? agentKind)
	{
		var processes = ProcessSnapshot.ReadProcessTable();
		var windows = GetVisibleWindows();
		int currentId = processId ?? 0;
		for (int index = 0; index < MaxAncestorCount; index++)
		{
			if (currentId <= 4)
			{
				break;
			}
			if (windows.TryGetValue(currentId, out var hwnd))
			{
				return hwnd;
			}
			foreach (var (childId, child) in processes)
			{
				if (child.Parent == currentId && child.Exe.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)
					&& windows.TryGetValue(childId, out var consoleWindow))
				{
					return consoleWindow;
				}
			}
			if (!processes.TryGetValue(currentId, out var process) || process.Parent == currentId)
			{
				break;
			}
			currentId = process.Parent;
		}
		return agentKind is AgentKind kind ? FindKnownAgentAppWindow(kind, processes, windows) : 0;
	}

	private static nint FindKnownAgentAppWindow(AgentKind kind, Dictionary<int, (int Parent, string Exe)> processes, Dictionary<int, nint> windows)
	{
		foreach (var (processId, hwnd) in windows)
		{
			if (processId <= 4 || processId == Environment.ProcessId)
			{
				continue;
			}
			string exeName = processes.TryGetValue(processId, out var process) ? process.Exe : "";
			string imagePath = GameProcessDetector.QueryProcessImagePath(processId);
			if (MatchesKnownAgentApp(kind, exeName, imagePath))
			{
				return hwnd;
			}
		}
		return 0;
	}

	private static bool MatchesKnownAgentApp(AgentKind kind, string exeName, string imagePath)
	{
		string fileName = imagePath.Length > 0 ? Path.GetFileName(imagePath) : exeName;
		return kind switch
		{
			AgentKind.Codex => imagePath.Contains("\\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) ||
				(imagePath.Contains("Codex", StringComparison.OrdinalIgnoreCase) &&
					(fileName.Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase) || fileName.Equals("codex.exe", StringComparison.OrdinalIgnoreCase))),
			AgentKind.Claude => fileName.Equals("Claude.exe", StringComparison.OrdinalIgnoreCase) ||
				imagePath.Contains("\\AnthropicClaude\\", StringComparison.OrdinalIgnoreCase) ||
				imagePath.Contains("\\Claude\\", StringComparison.OrdinalIgnoreCase),
			AgentKind.Antigravity => fileName.Equals("Antigravity.exe", StringComparison.OrdinalIgnoreCase) ||
				imagePath.Contains("\\Antigravity\\", StringComparison.OrdinalIgnoreCase),
			_ => false
		};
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
			if (((long)GetWindowLongPtr(hwnd, ExtendedStyle) & ToolWindowStyle) != 0 || GetWindowTextLength(hwnd) == 0)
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
