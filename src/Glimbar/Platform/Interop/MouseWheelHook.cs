using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal sealed class MouseWheelHook : IDisposable
{
	private delegate nint LowLevelMouseProc(int hookCode, nint wParam, nint lParam);

	private struct WheelHookMessage
	{
		public nint Window;

		public uint Id;

		public nint WParam;

		public nint LParam;

		public uint Time;

		public int X;

		public int Y;
	}

	private struct WheelHookRect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private const int LowLevelMouse = 14;

	private const uint MouseWheel = 522u;

	private const uint HorizontalWheel = 526u;

	private const uint Quit = 18u;

	private const uint GetWheelRouting = 8220u;

	private const int ExtendedStyle = -20;

	private const nint Transparent = 32;

	private readonly nint _window;

	private readonly LowLevelMouseProc _mouseCallback;

	private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();

	private volatile bool _enabled = true;

	private uint _threadId;

	private static bool _hookFailureLogged;

	private static bool _routingLogged;

	public MouseWheelHook(nint hwnd)
	{
		_window = hwnd;
		if (!_routingLogged && SystemParametersInfoW(GetWheelRouting, 0u, out var wheelRouting, 0u))
		{
			AppLogger.Log("Wheel: Windows sends the wheel to " + ((wheelRouting == 0) ? "the window with the focus (scroll inactive windows is off)" : "the window under the pointer") + "; Glimbar catches it over its own windows");
		}
		_routingLogged = true;
		_mouseCallback = OnMouseEvent;
		Thread thread = new Thread(RunMessageLoop);
		thread.IsBackground = true;
		thread.Name = "Wheel over the bar";
		thread.Start();
	}

	private void RunMessageLoop()
	{
		_threadId = GetCurrentThreadId();
		nint mouseHook = SetWindowsHookExW(LowLevelMouse, _mouseCallback, GetModuleHandleW(null), 0u);
		_ready.Set();
		if (mouseHook == 0)
		{
			if (!_hookFailureLogged)
			{
				AppLogger.Log($"Wheel: the wheel over Glimbar cannot be caught ({Marshal.GetLastWin32Error()}); it comes only as Windows sends it");
			}
			_hookFailureLogged = true;
		}
		else
		{
			WheelHookMessage message;
			while (GetMessageW(out message, 0, 0u, 0u) > 0)
			{
			}
			UnhookWindowsHookEx(mouseHook);
		}
	}

	private nint OnMouseEvent(int hookCode, nint wParam, nint lParam)
	{
		if (hookCode >= 0 && _enabled && (uint)wParam is MouseWheel or HorizontalWheel)
		{
			try
			{
				int screenX = Marshal.ReadInt32(lParam);
				int screenY = Marshal.ReadInt32(lParam, 4);
				int packedWheelDelta = Marshal.ReadInt32(lParam, 8) & -65536;
				// Windows' snap overlay sits inside the island's window rect; scrolling there belongs to the system.
				if (IsPointerOverWindow(screenX, screenY) && !SnapFlyoutDetector.ContainsPoint(screenX, screenY)
					&& PostMessageW(_window, (uint)wParam, packedWheelDelta, (screenY << 16) | (screenX & 0xFFFF)))
				{
					return 1;
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Wheel: catch: " + exception.Message);
			}
		}
		return CallNextHookEx(0, hookCode, wParam, lParam);
	}

	private bool IsPointerOverWindow(int screenX, int screenY)
	{
		if (IsWindowVisible(_window) && (GetWindowLongPtrW(_window, ExtendedStyle) & Transparent) == 0 && GetWindowRect(_window, out var bounds) && screenX >= bounds.Left && screenX < bounds.Right && screenY >= bounds.Top)
		{
			return screenY < bounds.Bottom;
		}
		return false;
	}

	public void Dispose()
	{
		_enabled = false;
		_ready.Wait(1000);
		if (_threadId != 0)
		{
			PostThreadMessageW(_threadId, Quit, 0, 0);
		}
	}

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	private static extern nint SetWindowsHookExW(int hookId, LowLevelMouseProc callback, nint moduleHandle, uint threadId);

	[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx")]
	private static extern bool UnhookWindowsHookEx(nint hook);

	[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
	private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out WheelHookMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "PostMessageW")]
	private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetWindowRect")]
	private static extern bool GetWindowRect(nint hwnd, out WheelHookRect rect);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtrW(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	private static extern bool SystemParametersInfoW(uint action, uint param, out uint value, uint winIni);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandleW(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();
}
