using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Glimbar.Platform.Interop;

/// <summary>Signals Caps/Num/Scroll Lock key presses so the lock state need not be polled per frame.</summary>
internal sealed class LockKeyHook : IDisposable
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
	private const uint CapsLock = 0x14u;
	private const uint NumLock = 0x90u;
	private const uint ScrollLock = 0x91u;

	private readonly Action _onLockKey;
	private readonly LowLevelKeyboardProc _keyboardCallback;
	private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
	private uint _threadId;

	public LockKeyHook(Action onLockKey)
	{
		_onLockKey = onLockKey;
		_keyboardCallback = OnKeyboardEvent;
		var thread = new Thread(RunMessageLoop)
		{
			IsBackground = true,
			Name = "Lock keys",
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
			PlatformLog.Log($"Lock keys: the keyboard cannot be watched ({Marshal.GetLastWin32Error()}); the slow check still runs");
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
				if (key is CapsLock or NumLock or ScrollLock)
					_onLockKey();
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Lock keys: key watch: " + exception.Message);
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
