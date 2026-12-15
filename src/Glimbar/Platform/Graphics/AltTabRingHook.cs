using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Graphics;

internal sealed class AltTabRingHook : IDisposable
{
	private delegate nint LowLevelKeyboardProc(int hookCode, nint wParam, nint lParam);

	private struct RingInput
	{
		public RingInput() { }

		public uint VirtualKey = default;

		public uint ScanCode = default;

		public uint Flags = default;

		public uint Time = default;

		public nint ExtraInfo = default;
	}

	private struct RingMouseHookData
	{
		public nint Window;

		public uint Id;

		public nint WParam;

		public nint LParam;

		public uint Time;

		public int X;

		public int Y;
	}

	private struct RingEvent
	{
		public uint Type;

		public RingInputUnion Data;
	}

	[StructLayout(LayoutKind.Explicit)]
	public struct RingInputUnion
	{
		[FieldOffset(0)]
		public RingKeyboardInput Keyboard;

		[FieldOffset(0)]
		public RingMouseInput Mouse;
	}

	public struct RingKeyboardInput
	{
		public RingKeyboardInput() { }

		public ushort VirtualKey;

		public ushort ScanCode = default;

		public uint Flags;

		public uint Time = default;

		public nint ExtraInfo;
	}

	public struct RingMouseInput
	{
		public RingMouseInput() { }

		public int Dx = default;

		public int Dy = default;

		public uint MouseData = default;

		public uint Flags = default;

		public uint Time = default;

		public nint ExtraInfo = default;
	}

	private const int LowLevelKeyboard = 13;

	private const int KeyDown = 256;

	private const int KeyUp = 257;

	private const int SystemKeyDown = 260;

	private const int SystemKeyUp = 261;

	private const int Quit = 18;

	private const uint TabKey = 9u;

	private const uint EnterKey = 13u;

	private const uint ShiftKey = 16u;

	private const uint AltKey = 18u;

	private const uint EscapeKey = 27u;

	private const uint LeftArrowKey = 37u;

	private const uint RightArrowKey = 39u;

	private const uint DeleteKey = 46u;

	private const uint LeftAltKey = 164u;

	private const uint RightAltKey = 165u;

	private const ushort MenuMaskKey = 232;

	private static readonly bool _allowInjectedKeysForTesting = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1";

	private const uint KeyboardInputType = 1u;

	private const uint KeyUpFlag = 2u;

	private const uint InjectedKeyFlag = 16u;

	private const nint MaskKeyMarker = 1313882444;

	private readonly Func<bool> _shouldShowRing;

	private readonly Action<RingKey> _onRingKey;

	private readonly LowLevelKeyboardProc _keyboardProc;

	private readonly Thread _hookThread;

	private readonly HashSet<uint> _suppressedKeyUps = new HashSet<uint>();

	private uint _hookThreadId;

	private nint _hookHandle;

	private volatile bool _ringActive;

	private bool _passThroughUntilAltRelease;

	public AltTabRingHook(Func<bool> shouldShowRing, Action<RingKey> onRingKey)
	{
		_shouldShowRing = shouldShowRing;
		_onRingKey = onRingKey;
		_keyboardProc = OnKeyboardEvent;
		_hookThread = new Thread(RunHookMessageLoop)
		{
			IsBackground = true,
			Name = "Alt+Tab keys",
			Priority = ThreadPriority.Highest
		};
		_hookThread.Start();
	}

	public void ResetRingState()
	{
		_ringActive = false;
	}

	private void RunHookMessageLoop()
	{
		_hookThreadId = GetCurrentThreadId();
		_hookHandle = SetWindowsHookExW(13, _keyboardProc, GetModuleHandleW((string?)null), 0u);
		if (_hookHandle == 0)
		{
			AppLogger.Log($"Alt+Tab ring: the keys cannot be watched ({Marshal.GetLastWin32Error()}); Windows' own Alt+Tab stays");
		}
		else
		{
			while (GetMessageW(out var message, 0, 0u, 0u) > 0)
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
				if (TryHandleRingKey(wParam, Marshal.PtrToStructure<RingInput>(lParam)))
				{
					return 1;
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Alt+Tab ring: key watch: " + exception.Message);
			}
		}
		return CallNextHookEx(0, hookCode, wParam, lParam);
	}

	private bool TryHandleRingKey(nint message, RingInput keyData)
	{
		if (keyData.ExtraInfo == 1313882444)
		{
			return false;
		}
		bool isKeyDown = message is 256 or 260;
		bool isKeyUp = message is 257 or 261;
		uint virtualKey = keyData.VirtualKey;
		bool isAlt = virtualKey is 18 or 164 or 165;
		if (isKeyUp && isAlt)
		{
			if (_ringActive)
			{
				_ringActive = false;
				_onRingKey(RingKey.Commit);
			}
			_passThroughUntilAltRelease = false;
			return false;
		}
		if (isKeyUp)
		{
			return _suppressedKeyUps.Remove(virtualKey);
		}
		if (!isKeyDown)
		{
			return false;
		}
		if (isAlt && !IsKeyDown(18u))
		{
			_passThroughUntilAltRelease = false;
		}
		bool shiftDown = IsKeyDown(16u);
		if (!_ringActive)
		{
			if (virtualKey != 9 || !IsKeyDown(18u) || ((keyData.Flags & 0x10) != 0 && !_allowInjectedKeysForTesting) || _passThroughUntilAltRelease)
			{
				return false;
			}
			if (!_shouldShowRing())
			{
				_passThroughUntilAltRelease = true;
				_onRingKey(RingKey.Passed);
				return false;
			}
			_ringActive = true;
			_suppressedKeyUps.Add(virtualKey);
			SendMaskKeyInputs(new RingEvent[2]
			{
				CreateKeyInput(232, false),
				CreateKeyInput(232, true)
			});
			_onRingKey(shiftDown ? RingKey.OpenBack : RingKey.Open);
			return true;
		}
		if (!IsKeyDown(18u))
		{
			_ringActive = false;
			_onRingKey(RingKey.Cancel);
			return false;
		}
		RingKey? ringKey = virtualKey switch
		{
			9u => (RingKey?)(shiftDown ? RingKey.Previous : RingKey.Next),
			39u => RingKey.Next,
			37u => RingKey.Previous,
			27u => RingKey.Cancel,
			13u => RingKey.Commit,
			46u => RingKey.CloseChosen,
			_ => null,
		};
		if (ringKey.HasValue)
		{
			RingKey action = ringKey.GetValueOrDefault();
			if (action is RingKey.Commit or RingKey.Cancel)
			{
				_ringActive = false;
			}
			_suppressedKeyUps.Add(virtualKey);
			_onRingKey(action);
			return true;
		}
		return false;
	}

	private static bool IsKeyDown(uint virtualKey)
	{
		return GetAsyncKeyState((int)virtualKey) < 0;
	}

	private static RingEvent CreateKeyInput(ushort virtualKey, bool keyUp)
	{
		return new RingEvent
		{
			Type = 1u,
			Data = new RingInputUnion
			{
				Keyboard = new RingKeyboardInput
				{
					VirtualKey = virtualKey,
					Flags = (keyUp ? 2u : 0u),
					ExtraInfo = 1313882444
				}
			}
		};
	}

	private static void SendMaskKeyInputs(RingEvent[] events)
	{
		if (SendInput((uint)events.Length, events, Marshal.SizeOf<RingEvent>()) != events.Length)
		{
			AppLogger.Log($"Alt+Tab ring: SendInput refused the mask key ({Marshal.GetLastWin32Error()})");
		}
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
	private static extern int GetMessageW(out RingMouseHookData message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	private static extern bool TranslateMessage(ref RingMouseHookData message);

	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessageW(ref RingMouseHookData message);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
	private static extern short GetAsyncKeyState(int virtualKey);

	[DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
	private static extern uint SendInput(uint eventCount, RingEvent[] inputs, int structSize);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandleW(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();
}
