using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarNumberKeyHook : IDisposable
{
	private delegate nint LowLevelKeyboardProc(int code, nint wParam, nint lParam);

	private struct WindowMessage
	{
		public nint _hwnd;

		public uint _message;

		public nint _wParam;

		public nint _lParam;

		public uint _time;

		public int _pointX;

		public int _pointY;
	}

	private const int WmKeyDown = 256;

	private const int WmKeyUp = 257;

	private const int WmSysKeyDown = 260;

	private const int WmSysKeyUp = 261;

	private const int VkAlt = 18;

	private const int VkLeftWindows = 91;

	private const int VkRightWindows = 92;

	private const int VkShift = 16;

	private const int VkControl = 17;

	private const int VkD = 68;

	private const int VkTab = 9;

	private const uint LowerIntegrityInjected = 0x02u;

	private const uint Injected = 0x10u;

	public static volatile ushort _numberKeyCode = 232;

	public static readonly ushort[] _numberKeyVirtualKeys = new ushort[9] { 232, 151, 152, 153, 154, 136, 137, 216, 217 };

	private readonly ShortcutHandler _shortcuts;

	private readonly Func<bool>? _startKeyActive;

	private readonly WindowsKeyTapDetector _windowsKeyTapDetector = new WindowsKeyTapDetector();

	private uint _lastMessageTime;

	private long _messageTimeAccumulator;

	private readonly LowLevelKeyboardProc _keyboardProc;

	private readonly Thread _hookThread;

	private readonly ManualResetEventSlim _hookReady = new ManualResetEventSlim();

	private uint _hookThreadId;

	private nint _hookHandle;

	public TaskbarNumberKeyHook(Func<int, bool> onNumberKey, Func<bool>? startKey = null,
		Func<bool>? toggleDesktop = null, Func<bool>? toggleTaskView = null)
	{
		_shortcuts = new ShortcutHandler(onNumberKey, startKey, IsKeyDown,
			static () => KeyboardInputSender.TrySendMarkedChord(_numberKeyCode), toggleDesktop, toggleTaskView);
		_startKeyActive = startKey;
		_keyboardProc = KeyboardHookProc;
		_hookThread = new Thread(HookThreadMain)
		{
			IsBackground = true,
			Name = "Number keys"
		};
		_hookThread.Start();
	}

	private void HookThreadMain()
	{
		_hookThreadId = GetCurrentThreadId2();
		_hookHandle = SetWindowsHookEx(13, _keyboardProc, GetModuleHandle(null), 0u);
		_hookReady.Set();
		if (_hookHandle == 0)
		{
			AppLogger.Log($"Taskbar: the keyboard cannot be watched ({Marshal.GetLastWin32Error()}); the Windows key with a number goes to Windows' own taskbar");
			return;
		}
		try
		{
			while (GetMessage(out var message, 0, 0u, 0u) > 0)
			{
				TranslateMessage(ref message);
				DispatchMessage(ref message);
			}
		}
		finally
		{
			UnhookWindowsHookEx(_hookHandle);
			_hookHandle = 0;
		}
	}

	private nint KeyboardHookProc(int code, nint wParam, nint lParam)
	{
		if (code >= 0)
		{
			try
			{
				uint inputFlags = (uint)Marshal.ReadInt32(lParam, 8);
				nint extra = Marshal.ReadIntPtr(lParam, 16);
				if (IsInjectedInput(extra, inputFlags))
				{
					// A physical Win key around a driver-generated Tab is a chord, not a Start tap.
					if (extra != KeyboardInputSender.ReplayMarker && wParam is WmKeyDown or WmSysKeyDown)
						_windowsKeyTapDetector.CancelTap();
					return CallNextHookEx(0, code, wParam, lParam);
				}
				uint keyCode = (uint)Marshal.ReadInt32(lParam);
				bool isKeyDown = wParam is WmKeyDown or WmSysKeyDown;
				bool isKeyUp = wParam is WmKeyUp or WmSysKeyUp;
				uint messageTime = (uint)Marshal.ReadInt32(lParam, 12);
				if (HandleTimedKey(keyCode, isKeyDown, isKeyUp, messageTime)
					|| _shortcuts.HandleKey(keyCode, isKeyDown, isKeyUp))
				{
					return 1;
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Taskbar: number key watch: " + exception.Message);
			}
		}
		return CallNextHookEx(0, code, wParam, lParam);
	}

	internal static bool IsInjectedInput(nint extraInfo, uint flags)
	{
		return extraInfo == KeyboardInputSender.ReplayMarker || (flags & (Injected | LowerIntegrityInjected)) != 0;
	}

	internal sealed class ShortcutHandler(Func<int, bool> activateSlot, Func<bool>? openSearch,
		Func<int, bool> isPressed, Action suppressWindowsKey, Func<bool>? toggleDesktop, Func<bool>? toggleTaskView = null)
	{
		private readonly HashSet<uint> _heldKeys = new();

		public bool HandleKey(uint keyCode, bool isKeyDown, bool isKeyUp)
		{
			if (isKeyUp)
			{
				return _heldKeys.Remove(keyCode);
			}
			if (!isKeyDown)
			{
				return false;
			}

			if (keyCode is not (VkD or VkTab) && !TaskbarNumberKeyNavigation.IsDigitKey(keyCode) && !SearchShortcutKey.IsSearchKey(keyCode))
			{
				return false;
			}
			bool windowsDown = isPressed(VkLeftWindows) || isPressed(VkRightWindows);
			if (!windowsDown)
			{
				_heldKeys.Remove(keyCode);
				return false;
			}
			if (_heldKeys.Contains(keyCode))
			{
				return true;
			}

			bool shift = isPressed(VkShift);
			bool control = isPressed(VkControl);
			bool alt = isPressed(VkAlt);
			bool handled = keyCode switch
			{
				VkD => !shift && !control && !alt && toggleDesktop?.Invoke() == true,
				VkTab => !shift && !control && !alt && toggleTaskView?.Invoke() == true,
				_ when SearchShortcutKey.MatchesWindowsSearchShortcut(keyCode, windowsDown, shift, control, alt) => openSearch?.Invoke() == true,
				_ => TaskbarNumberKeyNavigation.GetShortcutSlotIndex(keyCode, windowsDown, shift, control, alt) is int slot && activateSlot(slot)
			};
			if (!handled)
			{
				return false;
			}

			_heldKeys.Add(keyCode);
			suppressWindowsKey();
			return true;
		}
	}

	private bool HandleTimedKey(uint keyCode, bool isKeyDown, bool isKeyUp, uint messageTime)
	{
		_messageTimeAccumulator += messageTime - _lastMessageTime;
		_lastMessageTime = messageTime;
		uint releasedWindowsKey = _windowsKeyTapDetector.ProcessKeyEvent(keyCode, isKeyDown, isKeyUp, _messageTimeAccumulator);
		if (releasedWindowsKey != 0)
		{
			Func<bool>? isStartKeyActive = _startKeyActive;
			if (isStartKeyActive != null && isStartKeyActive())
			{
				return KeyboardInputSender.TrySendMarkedKeyEvents((_numberKeyCode, false), (_numberKeyCode, true), ((ushort)releasedWindowsKey, true));
			}
		}
		return false;
	}

	private static bool IsKeyDown(int virtualKey)
	{
		return GetCurrentThreadId(virtualKey) < 0;
	}

	[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
	private static extern short GetCurrentThreadId(int virtualKey);

	public void Dispose()
	{
		_hookReady.Wait(1000);
		if (_hookThreadId != 0)
		{
			PostThreadMessage(_hookThreadId, 18u, 0, 0);
		}
	}

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	private static extern nint SetWindowsHookEx(int hookType, LowLevelKeyboardProc callback, nint module, uint threadId);

	[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx")]
	private static extern bool UnhookWindowsHookEx(nint hookHandle);

	[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
	private static extern nint CallNextHookEx(nint hookHandle, int code, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetMessageW")]
	private static extern int GetMessage(out WindowMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	private static extern bool TranslateMessage(ref WindowMessage message);

	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessage(ref WindowMessage message);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessage(uint threadId, uint message, nint wParam, nint lParam);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandle(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId2();
}
