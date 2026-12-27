using System;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbandCallRelay
{
	private delegate bool EnumChildWindowsProc(nint childWindow, nint lParam);

	private const string _taskbandWindowProperty = "TaskbandHWND";

	private const string _relayWindowClass = "Glimbar.TaskbandRelay";

	private const uint _userMessageMin = 1024u;

	private const uint _userMessageMax = 32768u;

	private const uint _refreshMessage = 32849u;

	private const uint _sendMessageAbortIfHung = 2u;

	private const uint _sendTimeoutMs = 500u;

	private const uint _popupWindowStyle = 2147483648u;

	private const uint _relayWindowExStyle = 128u;

	private static readonly uint _shellHookMessage = Win32NativeApi.RegisterWindowMessage("SHELLHOOK");

	private static readonly uint _taskbarCreatedMessage = Win32NativeApi.RegisterWindowMessage("TaskbarCreated");

	private static readonly uint _processId = (uint)Environment.ProcessId;

	private readonly WindowProc _relayWndProc;

	private readonly nint _relayWindow;

	private nint _currentTaskbandWindow;

	private nint _explorerTaskbandWindow;

	private bool _missingTaskbandLogged;

	private int _relayedCallCount;

	internal bool Enabled { get; set; } = true;

	private TaskbandCallRelay(WindowProc relayWndProc, nint relayWindow)
	{
		_relayWndProc = relayWndProc;
		_relayWindow = relayWindow;
	}

	public static TaskbandCallRelay? Create()
	{
		TaskbandCallRelay? relay = null;
		WindowProc windowProc = (nint windowHandle, uint message, nint wParam, nint lParam) =>
		{
			if (relay == null)
			{
				return Win32NativeApi.DefWindowProc(windowHandle, message, wParam, lParam);
			}
			return relay.RelayWndProc(windowHandle, message, wParam, lParam);
		};
		nint moduleHandle = Win32NativeApi.GetModuleHandle(null);
		WindowClassEx windowClass = new WindowClassEx
		{
			Size = (uint)Marshal.SizeOf<WindowClassEx>(),
			WindowProc = Marshal.GetFunctionPointerForDelegate(windowProc),
			Instance = moduleHandle,
			ClassName = "Glimbar.TaskbandRelay"
		};
		Win32NativeApi.RegisterClassEx(ref windowClass);
		nint relayHandle = Win32NativeApi.CreateWindowEx(128u, "Glimbar.TaskbandRelay", "Glimbar taskband", 2147483648u, 0, 0, 0, 0, 0, 0, moduleHandle, 0);
		if (relayHandle == 0)
		{
			AppLogger.Log($"Taskbar: the window for apps' taskbar calls could not be made ({Marshal.GetLastWin32Error()}); apps' progress stays off Windows' own taskbar");
			return null;
		}
		relay = new TaskbandCallRelay(windowProc, relayHandle);
		return relay;
	}

	public void RefreshTaskband()
	{
		if (!Enabled) return;
		try
		{
			for (nint trayWindow = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null); trayWindow != 0; trayWindow = Win32NativeApi.FindWindowEx(0, trayWindow, "Shell_TrayWnd", null))
			{
				nint taskbandWindow = GetProp(trayWindow, "TaskbandHWND");
				if (taskbandWindow != 0 && taskbandWindow != _relayWindow && IsOwnProcessWindow(taskbandWindow))
				{
					_currentTaskbandWindow = taskbandWindow;
				}
				if (IsOwnProcessWindow(trayWindow))
				{
					SetTaskbandProperty(trayWindow, taskbandWindow, _relayWindow, "Glimbar's tray now hands apps' taskbar calls to Explorer too");
				}
				else
				{
					InstallRelay(trayWindow, taskbandWindow);
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: keeping apps' taskbar calls: " + exception.Message);
		}
	}

	private void InstallRelay(nint trayWindow, nint taskbandWindow)
	{
		if (_explorerTaskbandWindow == 0 || !IsWindow(_explorerTaskbandWindow))
		{
			_explorerTaskbandWindow = FindChildByClassName(trayWindow, "MSTaskSwWClass");
		}
		if (_explorerTaskbandWindow == 0)
		{
			if (!_missingTaskbandLogged)
			{
				AppLogger.Log("Taskbar: Explorer's taskband was not found; apps' taskbar calls stay with Glimbar's tray");
			}
			_missingTaskbandLogged = true;
		}
		else
		{
			SetTaskbandProperty(trayWindow, taskbandWindow, _explorerTaskbandWindow, "Explorer's taskbar has its taskbar calls back");
		}
	}

	private static void SetTaskbandProperty(nint trayWindow, nint reportedWindow, nint targetWindow, string message)
	{
		if (reportedWindow != targetWindow && SetProp(trayWindow, "TaskbandHWND", targetWindow))
		{
			AppLogger.Log($"Taskbar: {message} (it named 0x{reportedWindow:X})");
		}
	}

	private nint RelayWndProc(nint hwnd, uint message, nint wParam, nint lParam)
	{
		if (!Enabled) return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
		try
		{
			if (message == _taskbarCreatedMessage)
			{
				Win32NativeApi.PostMessage(_relayWindow, 32849u, 0, 0);
				return 0;
			}
			if (message == 32849)
			{
				RefreshTaskband();
				return 0;
			}
			if (message == _shellHookMessage || (message >= 1024 && message < 32768))
			{
				return ForwardToTaskband(message, wParam, lParam);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: an app's taskbar call: " + exception.Message);
		}
		return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
	}

	private nint ForwardToTaskband(uint message, nint wParam, nint lParam)
	{
		nint result = ((_currentTaskbandWindow != 0) ? Win32NativeApi.SendMessage(_currentTaskbandWindow, message, wParam, lParam) : 0);
		if (_explorerTaskbandWindow != 0 && LocaleIdentity.ShouldForwardTaskbandMessage(message, _shellHookMessage) && SendMessageTimeout(_explorerTaskbandWindow, message, wParam, lParam, 2u, 500u, out var _) != 0 && ++_relayedCallCount == 1)
		{
			AppLogger.Log("Taskbar: the first app's taskbar call went on to Explorer");
		}
		return result;
	}

	private static bool IsOwnProcessWindow(nint hwnd)
	{
		if (Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId) != 0)
		{
			return processId == _processId;
		}
		return false;
	}

	private static nint FindChildByClassName(nint parent, string className)
	{
		nint matchingWindow = 0;
		char[] classNameBuffer = new char[64];
		EnumChildWindows(parent, (nint childWindow, nint _) =>
		{
			int classNameLength = Win32NativeApi.GetClassName(childWindow, classNameBuffer, classNameBuffer.Length);
			if (classNameLength > 0 && new ReadOnlySpan<char>(classNameBuffer, 0, classNameLength).SequenceEqual(className))
			{
				matchingWindow = childWindow;
				return false;
			}
			return true;
		}, 0);
		return matchingWindow;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPropW")]
	private static extern nint GetProp(nint hwnd, string name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetPropW")]
	private static extern bool SetProp(nint hwnd, string name, nint value);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "EnumChildWindows")]
	private static extern bool EnumChildWindows(nint parent, EnumChildWindowsProc callback, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
	private static extern nint SendMessageTimeout(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}
