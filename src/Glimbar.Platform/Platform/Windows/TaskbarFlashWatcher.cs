using System;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

/// <summary>
/// Fallback for when Glimbar's own taskbar is not running (so TaskWindow.IsFlashing is unavailable):
/// listens for Explorer's HSHELL_FLASH and reports the flashing window's executable path.
/// </summary>
internal sealed class TaskbarFlashWatcher : IDisposable
{
	private const int HShellFlash = 0x8006;
	private const uint ProcessQueryLimitedInformation = 0x1000u;

	private readonly MessageWindow _window;
	private uint _shellHookMessage;
	private bool _registered;
	private volatile bool _disposed;

	public event Action<string>? AppFlashing;

	public TaskbarFlashWatcher()
	{
		_window = new MessageWindow("Taskbar flash events", OnMessage, Register, Unregister);
		_window.Start();
	}

	private void Register(nint hwnd)
	{
		_shellHookMessage = RegisterWindowMessageW("SHELLHOOK");
		_registered = _shellHookMessage != 0 && RegisterShellHookWindow(hwnd);
		if (!_registered)
			PlatformLog.Log($"Taskbar flash: shell events unavailable ({Marshal.GetLastWin32Error()}); new-message alerts fall back to the taskbar list");
	}

	private void Unregister(nint hwnd)
	{
		if (_registered)
			DeregisterShellHookWindow(hwnd);
		_registered = false;
	}

	private void OnMessage(uint message, nint wParam, nint lParam)
	{
		if (_disposed || _shellHookMessage == 0 || message != _shellHookMessage)
			return;
		if ((int)wParam != HShellFlash || lParam == 0)
			return;
		string? executable = ResolveExecutable(lParam);
		if (executable is null)
			return;
		try
		{
			AppFlashing?.Invoke(executable);
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Taskbar flash: event handler failed: " + exception.Message);
		}
	}

	private static string? ResolveExecutable(nint window)
	{
		try
		{
			Win32NativeApi.GetWindowThreadProcessId(window, out uint processId);
			if (processId == 0)
				return null;
			nint process = Win32NativeApi.OpenProcess(ProcessQueryLimitedInformation, false, processId);
			if (process == 0)
				return null;
			try
			{
				char[] imagePath = new char[1024];
				uint length = (uint)imagePath.Length;
				if (!Win32NativeApi.QueryFullProcessImageName(process, 0u, imagePath, ref length) || length == 0)
					return null;
				return new string(imagePath, 0, (int)length);
			}
			finally
			{
				Win32NativeApi.CloseHandle(process);
			}
		}
		catch (Exception)
		{
			return null;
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
