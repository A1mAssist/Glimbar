using System;
using System.Diagnostics;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed class ShellWindowWatcher
{
	private const uint ObjectShowEvent = 0x8002;
	private const uint SkipOwnProcess = 0x0002;
	private const int WindowObjectId = 0;
	private const int ChildIdSelf = 0;
	private const uint RootAncestor = 2;
	private const int ExtendedStyleIndex = -20;
	private const int TopmostStyle = 0x0008;
	private const int ToolWindowStyle = 0x0080;

	private readonly Win32NativeApi.WinEventProc _showCallback;
	private nint _hookHandle;

	public ShellWindowWatcher()
	{
		_showCallback = OnWindowShown;
	}

	public event Action<nint>? WindowShown;

	public void Start()
	{
		if (_hookHandle != 0)
		{
			return;
		}
		_hookHandle = Win32NativeApi.SetWinEventHook(ObjectShowEvent, ObjectShowEvent, 0, _showCallback, 0, 0, SkipOwnProcess);
		AppLogger.Log($"Window watch: on (show hook {(_hookHandle != 0 ? "set" : "refused")})");
	}

	public void Stop()
	{
		if (_hookHandle != 0)
		{
			Win32NativeApi.UnhookWinEvent(_hookHandle);
			_hookHandle = 0;
		}
	}

	private void OnWindowShown(nint hookHandle, uint eventType, nint windowHandle, int objectId,
		int childId, uint eventThreadId, uint eventTime)
	{
		if (objectId == WindowObjectId && childId == ChildIdSelf && IsTrackableWindow(windowHandle))
		{
			WindowShown?.Invoke(windowHandle);
		}
	}

	private static bool IsTrackableWindow(nint hWnd)
	{
		if (hWnd == 0 || Win32NativeApi.GetAncestor(hWnd, RootAncestor) != hWnd || !Win32NativeApi.IsWindowVisible(hWnd))
		{
			return false;
		}
		nint styles = Win32NativeApi.GetWindowLongPtr(hWnd, ExtendedStyleIndex);
		return (styles & (TopmostStyle | ToolWindowStyle)) == 0;
	}

	public static string DescribeWindow(nint hWnd)
	{
		var className = new char[128];
		int length = Win32NativeApi.GetClassName(hWnd, className, className.Length);
		return $"{GetProcessName(hWnd)} ({new string(className, 0, Math.Max(0, length))})";
	}

	private static string GetProcessName(nint hWnd)
	{
		if (Win32NativeApi.GetWindowThreadProcessId(hWnd, out uint processId) == 0)
		{
			return "?";
		}
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			return process.ProcessName;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			// The process may have exited since the window was reported.
			return "?";
		}
	}
}
