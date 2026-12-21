using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Glimbar.Platform.Interop;

internal sealed class BrightnessKeyHook : IDisposable
{
	private delegate nint LowLevelKeyboardProc(int hookCode, nint wParam, nint lParam);

	private struct NativeMessage
	{
		public nint Window;
		public uint Id;
		public nint WParam;
		public nint LParam;
		public uint Time;
		public int X;
		public int Y;
	}

	private const int LowLevelKeyboard = 13;
	private const int KeyDown = 256;
	private const int SystemKeyDown = 260;
	private const int Quit = 18;
	private const uint BrightnessDown = 174u;
	private const uint BrightnessUp = 175u;

	private readonly Action<bool> _onBrightnessKey;
	private readonly LowLevelKeyboardProc _keyboardCallback;
	private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
	private uint _threadId;

	public BrightnessKeyHook(Action<bool> onBrightnessKey)
	{
		_onBrightnessKey = onBrightnessKey;
		_keyboardCallback = OnKeyboardEvent;
		var thread = new Thread(RunMessageLoop)
		{
			IsBackground = true,
			Name = "Brightness keys",
		};
		thread.Start();
	}

	private void RunMessageLoop()
	{
		_threadId = GetCurrentThreadId();
		PeekMessageW(out _, 0, 0u, 0u, 0u);
		nint hook = SetWindowsHookExW(LowLevelKeyboard, _keyboardCallback, GetModuleHandleW(null), 0u);
		_ready.Set();
		if (hook == 0)
		{
			PlatformLog.Log($"Brightness: the brightness keys cannot be watched ({Marshal.GetLastWin32Error()})");
			return;
		}
		while (GetMessageW(out NativeMessage message, 0, 0u, 0u) > 0)
		{
		}
		UnhookWindowsHookEx(hook);
	}

	private nint OnKeyboardEvent(int hookCode, nint wParam, nint lParam)
	{
		if (hookCode >= 0 && wParam is KeyDown or SystemKeyDown)
		{
			try
			{
				uint key = (uint)Marshal.ReadInt32(lParam);
				if (key is BrightnessDown or BrightnessUp)
					_onBrightnessKey(key == BrightnessUp);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Brightness: key watch: " + exception.Message);
			}
		}
		return CallNextHookEx(0, hookCode, wParam, lParam);
	}

	public void Dispose()
	{
		_ready.Wait(1000);
		if (_threadId != 0)
			PostThreadMessageW(_threadId, Quit, 0, 0);
	}

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	private static extern nint SetWindowsHookExW(int hookId, LowLevelKeyboardProc callback, nint moduleHandle, uint threadId);

	[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx")]
	private static extern bool UnhookWindowsHookEx(nint hook);

	[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
	private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out NativeMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "PeekMessageW")]
	private static extern bool PeekMessageW(out NativeMessage message, nint hwnd, uint filterMin, uint filterMax, uint remove);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandleW(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();
}
