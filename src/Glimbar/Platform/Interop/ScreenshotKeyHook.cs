using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Interop;

internal sealed class ScreenshotKeyHook : IDisposable
{
	private delegate nint LowLevelKeyboardProc(int hookCode, nint wParam, nint lParam);

	private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

	public struct KeyboardHookData
	{
		public KeyboardHookData() { }
		public uint VirtualKey = default;

		public uint ScanCode = default;

		public uint Flags = default;

		public uint Time = default;

		public nint ExtraInfo = default;
	}

	private struct ScreenshotHookMessage
	{
		public nint Window;

		public uint Id;

		public nint WParam;

		public nint LParam;

		public uint Time;

		public int X;

		public int Y;
	}

	internal struct ScreenshotInput
	{
		public uint Type;

		public ScreenshotInputUnion Data;
	}

	[StructLayout(LayoutKind.Explicit)]
	public struct ScreenshotInputUnion
	{
		[FieldOffset(0)]
		public ScreenshotKeyboardInput Keyboard;

		[FieldOffset(0)]
		public ScreenshotMouseInput Mouse;
	}

	public struct ScreenshotKeyboardInput
	{
		public ScreenshotKeyboardInput() { }
		public ushort VirtualKey;

		public ushort ScanCode;

		public uint Flags;

		public uint Time = default;

		public nint ExtraInfo;
	}

	public struct ScreenshotMouseInput
	{
		public ScreenshotMouseInput() { }
		public int DeltaX = default;

		public int DeltaY = default;

		public uint MouseData = default;

		public uint Flags = default;

		public uint Time = default;

		public nint ExtraInfo = default;
	}

	private const nint ReplayMarker = 1313887048;

	private const int CompletionTimeoutMs = 900;

	private const int LowLevelKeyboard = 13;

	private const int KeyDown = 256;

	private const int KeyUp = 257;

	private const int SystemKeyDown = 260;

	private const int SystemKeyUp = 261;

	private const ushort Shift = 16;

	private const ushort Control = 17;

	private const ushort Alt = 18;

	private const ushort LeftWindows = 91;

	private const ushort RightWindows = 92;

	private const ushort MenuMask = 232;

	private const uint KeyboardInput = 1u;

	private const uint ExtendedKey = 1u;

	private const uint KeyUpFlag = 2u;

	private readonly Func<bool> _isEnabled;

	private readonly Action<ScreenshotKey, Action> _requestScreenshot;

	private readonly LowLevelKeyboardProc _keyboardCallback;

	private readonly Thread _hookThread;

	private readonly HashSet<uint> _heldShortcuts = new HashSet<uint>();

	private uint _hookThreadId;

	private nint _hookHandle;

	private int _shortcutPending;

	public ScreenshotKeyHook(Func<bool> isEnabled, Action<ScreenshotKey, Action> requestScreenshot)
	{
		_isEnabled = isEnabled;
		_requestScreenshot = requestScreenshot;
		_keyboardCallback = OnKeyboardEvent;
		_hookThread = new Thread(RunMessageLoop)
		{
			IsBackground = true,
			Name = "Screenshot keys"
		};
		_hookThread.Start();
	}

	private void RunMessageLoop()
	{
		_hookThreadId = GetCurrentThreadId();
		_hookHandle = SetWindowsHookExW(LowLevelKeyboard, _keyboardCallback, GetModuleHandleW((string?)null), 0u);
		if (_hookHandle == 0)
		{
			AppLogger.Log($"Screenshots: the screenshot keys cannot be watched ({Marshal.GetLastWin32Error()}); glass stays out of screenshots");
		}
		else
		{
			ScreenshotHookMessage message;
			while (GetMessageW(out message, 0, 0u, 0u) > 0)
			{
				TranslateMessage(ref message);
				DispatchMessageW(ref message);
			}
			UnhookWindowsHookEx(_hookHandle);
			_hookHandle = 0;
		}
	}

	private nint OnKeyboardEvent(int hookCode, nint wParam, nint lParam)
	{
		if (hookCode >= 0)
		{
			try
			{
				if (TryHandleShortcut(wParam, Marshal.PtrToStructure<KeyboardHookData>(lParam)))
				{
					return 1;
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screenshots: key watch: " + exception.Message);
			}
		}
		return CallNextHookEx(0, hookCode, wParam, lParam);
	}

	private bool TryHandleShortcut(nint message, KeyboardHookData data)
	{
		if (data.ExtraInfo == ReplayMarker)
			return false;

		uint key = data.VirtualKey;
		if (message is KeyUp or SystemKeyUp)
			return _heldShortcuts.Remove(key);
		if (message is not (KeyDown or SystemKeyDown))
			return false;
		if (_heldShortcuts.Contains(key))
			return true;

		bool windowsPressed = IsPressed(LeftWindows) || IsPressed(RightWindows);
		var shortcut = ScreenshotKeyMap.ClassifyKey(key, windowsPressed, IsPressed(Shift));
		if (shortcut == ScreenshotKey.None || Volatile.Read(ref _shortcutPending) != 0 || !_isEnabled())
			return false;

		Volatile.Write(ref _shortcutPending, 1);
		_heldShortcuts.Add(key);
		if (windowsPressed || IsPressed(Alt))
			SendShortcutInputs([CreateKeyboardInput(MenuMask, false), CreateKeyboardInput(MenuMask, true)]);

		ushort[] modifiers = new ushort[] { Shift, Control, Alt, LeftWindows }
			.Where(modifier => modifier == LeftWindows ? windowsPressed : IsPressed(modifier)).ToArray();
		DispatchShortcut(shortcut, (ushort)key, modifiers);
		return true;
	}

	private void DispatchShortcut(ScreenshotKey shortcut, ushort key, ushort[] modifiers)
	{
		// The UI completion and timeout compete for the same pending shortcut.
		int completed = 0;
		void Complete()
		{
			if (Interlocked.Exchange(ref completed, 1) != 0)
				return;
			try
			{
				ReplayShortcut(key, modifiers);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screenshots: the key could not go on: " + exception.Message);
			}
			finally
			{
				Volatile.Write(ref _shortcutPending, 0);
			}
		}

		_ = Task.Delay(CompletionTimeoutMs).ContinueWith(_ => Complete(), TaskScheduler.Default);
		_ = Task.Run(() =>
		{
			try
			{
				_requestScreenshot(shortcut, Complete);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screenshots: " + exception.Message);
				Complete();
			}
		});
	}

	private static void ReplayShortcut(ushort key, ushort[] modifiers)
	{
		var strokes = ScreenshotKeyMap.BuildSyntheticStrokes(key, modifiers,
			modifier => IsPressed(modifier) || (modifier == LeftWindows && IsPressed(RightWindows)));
		SendShortcutInputs(strokes.Select(stroke => CreateKeyboardInput(stroke.Key, stroke.Up)).ToArray());
	}

	private static bool IsPressed(ushort virtualKey)
	{
		return GetAsyncKeyState((int)virtualKey) < 0;
	}

	private static ScreenshotInput CreateKeyboardInput(ushort virtualKey, bool keyUp)
	{
		bool isExtendedKey = virtualKey is 44 or LeftWindows or RightWindows;
		return new ScreenshotInput
		{
			Type = KeyboardInput,
			Data = new ScreenshotInputUnion
			{
				Keyboard = new ScreenshotKeyboardInput
				{
					VirtualKey = virtualKey,
					ScanCode = (ushort)MapVirtualKeyW(virtualKey, 0u),
					Flags = (isExtendedKey ? ExtendedKey : 0u) | (keyUp ? KeyUpFlag : 0u),
					ExtraInfo = ReplayMarker
				}
			}
		};
	}

	private static void SendShortcutInputs(ScreenshotInput[] inputs)
	{
		if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<ScreenshotInput>()) != inputs.Length)
		{
			AppLogger.Log($"Screenshots: SendInput refused the key ({Marshal.GetLastWin32Error()})");
		}
	}

	public static bool IsSnippingOverlayVisible()
	{
		HashSet<uint> snippingProcesses = new HashSet<uint>();
		string[] processNames = new string[2]
		{
			"ScreenClippingHost",
			"SnippingTool"
		};
		for (int index = 0; index < processNames.Length; index++)
		{
			Process[] processesByName = Process.GetProcessesByName(processNames[index]);
			foreach (Process process in processesByName)
			{
				using (process)
				{
					snippingProcesses.Add((uint)process.Id);
				}
			}
		}
		if (snippingProcesses.Count == 0)
		{
			return false;
		}
		bool hasFullscreenWindow = false;
		EnumWindows((nint hwnd, nint lParam) =>
		{
			if (!Win32NativeApi.IsWindowVisible(hwnd))
			{
				return true;
			}
			GetWindowThreadProcessId(hwnd, out var processId);
			if (!snippingProcesses.Contains(processId) || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect windowBounds))
			{
				return true;
			}
			nint monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint
			{
				X = windowBounds.Left + windowBounds.Width / 2,
				Y = windowBounds.Top + windowBounds.Height / 2
			}, 2u);
			MonitorInfo monitorInfo = new MonitorInfo
			{
				Size = (uint)Marshal.SizeOf<MonitorInfo>()
			};
			if (monitor == 0 || !Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo))
			{
				return true;
			}
			NativeRect monitorBounds = monitorInfo.Bounds;
			hasFullscreenWindow = (double)windowBounds.Width >= (double)monitorBounds.Width * 0.9 && (double)windowBounds.Height >= (double)monitorBounds.Height * 0.9;
			return !hasFullscreenWindow;
		}, 0);
		return hasFullscreenWindow;
	}

	public void Dispose()
	{
		if (_hookThreadId != 0)
		{
			PostThreadMessageW(_hookThreadId, 18u, 0, 0);
		}
	}

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	private static extern nint SetWindowsHookExW(int hookId, LowLevelKeyboardProc callback, nint moduleHandle, uint threadId);

	[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx")]
	private static extern bool UnhookWindowsHookEx(nint hook);

	[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
	private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out ScreenshotHookMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	private static extern bool TranslateMessage(ref ScreenshotHookMessage message);

	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessageW(ref ScreenshotHookMessage message);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
	private static extern short GetAsyncKeyState(int virtualKey);

	[DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
	private static extern uint MapVirtualKeyW(uint code, uint mapType);

	[DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
	private static extern uint SendInput(uint eventCount, ScreenshotInput[] inputs, int structSize);

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandleW(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();
}
