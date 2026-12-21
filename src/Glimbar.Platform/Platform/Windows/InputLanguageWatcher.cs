using System;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

/// <summary>Signals when the foreground window's input language or layout may have changed.</summary>
public sealed class InputLanguageWatcher : IDisposable
{
	private const int HShellWindowActivated = 4;
	private const int HShellLanguage = 8;
	private const int HShellMonitorChanged = 16;
	private const int HShellRudeAppActivated = 32772;
	private const uint WmInputLangChange = 0x0051;

	private readonly MessageWindow _window;
	private uint _shellHookMessage;
	private bool _shellHookRegistered;
	private volatile bool _disposed;

	public event Action? Changed;

	public InputLanguageWatcher()
	{
		_window = new MessageWindow("Input language events", OnMessage, Register, Unregister);
		_window.Start();
	}

	private void Register(nint hwnd)
	{
		_shellHookMessage = RegisterWindowMessageW("SHELLHOOK");
		_shellHookRegistered = _shellHookMessage != 0 && RegisterShellHookWindow(hwnd);
		if (!_shellHookRegistered)
			PlatformLog.Log($"Input language: shell events unavailable ({Marshal.GetLastWin32Error()}); the taskbar indicator still polls");
	}

	private void Unregister(nint hwnd)
	{
		if (_shellHookRegistered)
			DeregisterShellHookWindow(hwnd);
		_shellHookRegistered = false;
	}

	private void OnMessage(uint message, nint wParam, nint lParam)
	{
		if (_disposed)
			return;
		bool relevant = message == WmInputLangChange
			|| (_shellHookMessage != 0 && message == _shellHookMessage
				&& (int)wParam is HShellLanguage or HShellWindowActivated or HShellRudeAppActivated or HShellMonitorChanged);
		if (!relevant)
			return;
		try
		{
			Changed?.Invoke();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Input language: event handler failed: " + exception.Message);
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_window.Dispose();
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
	private static extern uint RegisterWindowMessageW(string message);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterShellHookWindow(nint hwnd);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool DeregisterShellHookWindow(nint hwnd);
}
