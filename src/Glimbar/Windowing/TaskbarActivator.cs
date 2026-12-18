using System;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal static class TaskbarActivator
{
	private const uint SystemCommandMessage = 0x0112;
	private const nint MinimizeSystemCommand = 0xF020;
	private const nint RestoreSystemCommand = 0xF120;
	private const int ShowMinimized = 6;
	private const int ShowRestored = 9;
	private const int AnyProcessId = -1;
	private const uint RootOwner = 3;
	private const int LeftWindowsKey = 0x5B;
	private const int RightWindowsKey = 0x5C;

	public static bool LoopDebugEnabled { get; } = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";

	public static void ActivateWindow(nint hWnd)
	{
		bool wasMinimized = Win32NativeApi.IsIconic(hWnd);
		nint previousForeground = Win32NativeApi.GetForegroundWindow();
		if (wasMinimized && !Win32NativeApi.PostMessage(hWnd, SystemCommandMessage, RestoreSystemCommand, 0))
		{
			Win32NativeApi.ShowWindowAsync(hWnd, ShowRestored);
		}

		nint popup = GetLastActivePopup(hWnd);
		nint target = popup != 0 && Win32NativeApi.IsWindowVisible(popup) ? popup : hWnd;
		bool granted = Win32NativeApi.SetForegroundWindow(target);
		if (!granted)
		{
			SwitchToThisWindow(target, true);
		}

		if (LoopDebugEnabled)
		{
			string popupDetails = target == hWnd ? "" : $" (its pop-up 0x{target:X})";
			bool wasOurWindow = previousForeground != 0 &&
				Win32NativeApi.GetWindowThreadProcessId(previousForeground, out uint processId) != 0 &&
				processId == (uint)Environment.ProcessId;
			AppLogger.Log($"Taskbar: activate {GetProcessName(hWnd)} 0x{hWnd:X}{popupDetails}, minimized={wasMinimized}, " +
				$"front before={GetProcessName(previousForeground)} 0x{previousForeground:X}{(wasOurWindow ? " (ours)" : "")}, " +
				$"granted={granted}, front now={GetProcessName(Win32NativeApi.GetForegroundWindow())}, still minimized={Win32NativeApi.IsIconic(hWnd)}");
		}
		if (!granted && Win32NativeApi.GetForegroundWindow() != target)
		{
			AppLogger.Log("Taskbar: Windows kept the window behind");
		}
	}

	public static bool IsAncestorOrSelf(nint hWnd, nint candidateAncestor) =>
		candidateAncestor != 0 && (candidateAncestor == hWnd || Win32NativeApi.GetAncestor(candidateAncestor, RootOwner) == hWnd);

	public static bool IsTaskbarProcess(nint hWnd) => IsTaskbarProcess(hWnd, includeShellHost: false);

	internal static bool IsTaskbarProcess(nint hWnd, bool includeShellHost)
	{
		string name = GetProcessName(hWnd);
		return name.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
			name.Equals("SearchHost", StringComparison.OrdinalIgnoreCase) ||
			(includeShellHost && name.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase));
	}

	public static string GetProcessName(nint hWnd)
	{
		if (hWnd == 0 || Win32NativeApi.GetWindowThreadProcessId(hWnd, out uint processId) == 0)
		{
			return string.Empty;
		}
		return GetProcessName((int)processId);
	}

	internal static string GetProcessName(int processId)
	{
		return processId <= 0
			? string.Empty
			: Path.GetFileNameWithoutExtension(GameProcessDetector.QueryProcessImagePath(processId));
	}

	public static bool IsMinimized(nint hWnd) => Win32NativeApi.IsIconic(hWnd);

	public static nint GetForeignForegroundWindow()
	{
		nint foreground = Win32NativeApi.GetForegroundWindow();
		return IsForeignProcessWindow(foreground) ? foreground : 0;
	}

	public static bool IsForeignProcessWindow(nint hWnd) =>
		hWnd != 0 && Win32NativeApi.GetWindowThreadProcessId(hWnd, out uint processId) != 0 &&
		processId != (uint)Environment.ProcessId;

	public static void RestoreAndFocusPopup(nint hWnd, nint popupHandle)
	{
		if (popupHandle != 0 && Win32NativeApi.GetForegroundWindow() != popupHandle)
		{
			Win32NativeApi.SetForegroundWindow(popupHandle);
		}
		if (!Win32NativeApi.PostMessage(hWnd, SystemCommandMessage, MinimizeSystemCommand, 0))
		{
			Win32NativeApi.ShowWindowAsync(hWnd, ShowMinimized);
		}
	}

	public static void AllowForegroundActivation() => AllowSetForegroundWindow(AnyProcessId);

	internal static bool AllowForegroundActivation(int processId) =>
		processId > 0 && AllowSetForegroundWindow(processId);

	public static bool IsWindowsKeyDown() =>
		Win32NativeApi.GetAsyncKeyState(LeftWindowsKey) < 0 || Win32NativeApi.GetAsyncKeyState(RightWindowsKey) < 0;

	[DllImport("user32.dll")]
	private static extern nint GetLastActivePopup(nint hWnd);

	[DllImport("user32.dll")]
	private static extern void SwitchToThisWindow(nint hWnd, bool altTab);

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(int processId);
}
