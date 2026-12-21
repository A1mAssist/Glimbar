using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Graphics;

internal static class SystemActionService
{
	private struct SystemInput
	{
		public uint Type;

		public SystemInputUnion Data;
	}

	[StructLayout(LayoutKind.Explicit)]
	public struct SystemInputUnion
	{
		[FieldOffset(0)]
		public SystemMouseInput Mouse;

		[FieldOffset(0)]
		public SystemKeyboardInput Keyboard;
	}

	public struct SystemMouseInput
	{
		public SystemMouseInput() { }

		public int DeltaX;

		public int DeltaY;

		public uint MouseData;

		public uint Flags;

		public uint Time = default;

		public nuint ExtraInfo = default;
	}

	public struct SystemKeyboardInput
	{
		public SystemKeyboardInput() { }

		public ushort VirtualKey;

		public ushort ScanCode;

		public uint Flags;

		public uint Time = default;

		public nuint ExtraInfo = default;
	}

	private const uint MouseInputType = 0u;

	private const uint KeyboardInputType = 1u;

	private const uint ExtendedKeyFlag = 1u;

	private const uint KeyUpFlag = 2u;

	private const uint UnicodeKeyFlag = 4u;

	private const uint MouseMoveFlag = 1u;

	private const uint MouseWheelFlag = 2048u;

	private const uint MouseHorizontalWheelFlag = 4096u;

	private const ushort ControlKey = 17;

	private const int WheelDeltaPerNotch = 120;

	private const string PowerActionDelaySeconds = "30";

	private const uint ProcessQueryLimitedInformation = 4096u;

	private const uint TokenQuery = 8u;

	private const int TokenElevationInfoClass = 20;

	private static readonly Lazy<bool> CurrentProcessElevatedOrUnknown = new Lazy<bool>(() => IsElevatedOrInaccessible(Environment.ProcessId));

	private const int WtsSessionInfoEx = 25;

	private const int WtsSessionStateLock = 0;

	private const int WtsInfoExLevel = 1;

	private const int SessionFlagsOffset = 16;

	private const uint WtsCurrentSession = uint.MaxValue;

	private static (uint Down, uint Up) GetMouseButtonFlags(string button)
	{
		if (!(button == "right"))
		{
			if (button == "middle")
			{
				return (Down: 32u, Up: 64u);
			}
			return (Down: 2u, Up: 4u);
		}
		return (Down: 8u, Up: 16u);
	}

	public static bool IsForegroundWindowAboveCurrentPrivilege()
	{
		nint foregroundWindow = GetForegroundWindow();
		if (foregroundWindow == 0)
		{
			return false;
		}
		GetWindowThreadProcessId(foregroundWindow, out var foregroundProcessId);
		if (foregroundProcessId != 0 && !CurrentProcessElevatedOrUnknown.Value)
		{
			return IsElevatedOrInaccessible((int)foregroundProcessId);
		}
		return false;
	}

	private static bool IsElevatedOrInaccessible(int processId)
	{
		nint processHandle = OpenProcess(4096u, false, (uint)processId);
		if (processHandle == 0)
		{
			return true;
		}
		try
		{
			if (!OpenProcessToken(processHandle, 8u, out var tokenHandle))
			{
				return true;
			}
			try
			{
				uint elevationFlag;
				int returnedLength;
				return !GetTokenInformation(tokenHandle, 20, out elevationFlag, 4, out returnedLength) || elevationFlag != 0;
			}
			finally
			{
				CloseHandle(tokenHandle);
			}
		}
		finally
		{
			CloseHandle(processHandle);
		}
	}

	public static void ThrowIfForegroundWindowRequiresElevation()
	{
		if (IsForegroundWindowAboveCurrentPrivilege())
		{
			throw new AdminWindowException();
		}
	}

	public static void MoveMouseBy(int deltaX, int deltaY)
	{
		SendCheckedInputBatch(CreateMouseInput(1u, deltaX, deltaY));
	}

	public static void ClickMouseButton(string button)
	{
		var (downFlags, upFlags) = GetMouseButtonFlags(button);
		SendCheckedInputBatch(CreateMouseInput(downFlags), CreateMouseInput(upFlags));
	}

	public static void PressMouseButton(string button)
	{
		SendCheckedInputBatch(CreateMouseInput(GetMouseButtonFlags(button).Down));
	}

	public static void ReleaseMouseButton(string button)
	{
		SendInputBatch(CreateMouseInput(GetMouseButtonFlags(button).Up));
	}

	public static void ScrollMouseWheel(int notches)
	{
		SendCheckedInputBatch(CreateMouseInput(2048u, 0, 0, (uint)(notches * 120)));
	}

	public static void ScrollMouseHorizontal(int notches)
	{
		SendCheckedInputBatch(CreateMouseInput(4096u, 0, 0, (uint)(notches * 120)));
	}

	public static void ZoomMouseWheel(int notches)
	{
		SendCheckedInputBatch(CreateVirtualKeyInput(17, 0u), CreateMouseInput(2048u, 0, 0, (uint)(notches * 120)), CreateVirtualKeyInput(17, 2u));
	}

	public static bool IsSessionLocked()
	{
		if (!WTSQuerySessionInformationW(0, WtsCurrentSession, WtsSessionInfoEx, out var sessionInfo, out var sessionInfoBytes))
		{
			return false;
		}
		try
		{
			if (sessionInfoBytes < 20 || Marshal.ReadInt32(sessionInfo) != WtsInfoExLevel)
			{
				return false;
			}
			return Marshal.ReadInt32(sessionInfo, SessionFlagsOffset) == WtsSessionStateLock;
		}
		finally
		{
			WTSFreeMemory(sessionInfo);
		}
	}

	public static void TypeText(string text)
	{
		ThrowIfForegroundWindowRequiresElevation();
		foreach (var segment in Utf16TextSegmenter.EnumerateSegments(text))
		{
			int start = segment.Start;
			int length = segment.Length;
			SystemInput[] keyInputs = new SystemInput[length * 2];
			for (int index = 0; index < length; index++)
			{
				keyInputs[index] = CreateUnicodeInput(text[start + index], 4u);
				keyInputs[length + index] = CreateUnicodeInput(text[start + index], 6u);
			}
			SendInputBatch(keyInputs);
		}
	}

	public static void PressKey(string name, int repeatCount)
	{
		var (virtualKey, extended) = KeyboardKeyMap.TryGetKeyCode(name) ?? throw new ArgumentException("Unknown key " + name, "name");
		ThrowIfForegroundWindowRequiresElevation();
		uint flags = (extended ? 1u : 0u);
		for (int index = 0; index < Math.Clamp(repeatCount, 1, 20); index++)
		{
			SendInputBatch(CreateVirtualKeyInput(virtualKey, flags), CreateVirtualKeyInput(virtualKey, flags | 2));
		}
	}

	public static void ShowDesktop()
	{
		if (!IsForegroundWindowAboveCurrentPrivilege())
		{
			KeyboardInputSender.TrySendChord(91, 68);
		}
		else
		{
			StartHiddenProcess("powershell.exe", "-NoProfile", "-Command", "(New-Object -ComObject Shell.Application).MinimizeAll()");
		}
	}

	public static void LockComputer()
	{
		if (!LockWorkStation())
		{
			throw new IOException("Windows did not lock");
		}
	}

	public static void SleepComputer()
	{
		if (!SetSuspendState(false, false, false))
		{
			throw new IOException("Windows did not sleep");
		}
	}

	public static void ScheduleRestart()
	{
		StartHiddenProcess("shutdown.exe", "/r", "/t", "30");
	}

	public static void ScheduleShutdown()
	{
		StartHiddenProcess("shutdown.exe", "/s", "/t", "30");
	}

	private static void StartHiddenProcess(string executable, params string[] arguments)
	{
		ProcessStartInfo startInfo = new ProcessStartInfo(executable)
		{
			CreateNoWindow = true,
			UseShellExecute = false
		};
		foreach (string argument in arguments)
		{
			startInfo.ArgumentList.Add(argument);
		}
		using (Process.Start(startInfo))
		{
		}
	}

	private static SystemInput CreateMouseInput(uint flags, int deltaX = 0, int deltaY = 0, uint mouseData = 0u)
	{
		return new SystemInput
		{
			Type = 0u,
			Data = new SystemInputUnion
			{
				Mouse = new SystemMouseInput
				{
					DeltaX = deltaX,
					DeltaY = deltaY,
					MouseData = mouseData,
					Flags = flags
				}
			}
		};
	}

	private static SystemInput CreateVirtualKeyInput(ushort virtualKey, uint flags)
	{
		return new SystemInput
		{
			Type = 1u,
			Data = new SystemInputUnion
			{
				Keyboard = new SystemKeyboardInput
				{
					VirtualKey = virtualKey,
					Flags = flags
				}
			}
		};
	}

	private static SystemInput CreateUnicodeInput(char character, uint flags)
	{
		return new SystemInput
		{
			Type = 1u,
			Data = new SystemInputUnion
			{
				Keyboard = new SystemKeyboardInput
				{
					ScanCode = character,
					Flags = flags
				}
			}
		};
	}

	private static void SendCheckedInputBatch(params SystemInput[] inputs)
	{
		ThrowIfForegroundWindowRequiresElevation();
		SendInputBatch(inputs);
	}

	private static void SendInputBatch(params SystemInput[] inputs)
	{
		if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<SystemInput>()) != inputs.Length)
		{
			throw new IOException("SendInput was refused");
		}
	}

	[DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
	private static extern uint SendInput(uint eventCount, [In] SystemInput[] inputs, int structSize);

	[DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "LockWorkStation")]
	private static extern bool LockWorkStation();

	[DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
	private static extern bool WTSQuerySessionInformationW(nint server, uint sessionId, int infoClass, out nint buffer, out uint bytesReturned);

	[DllImport("wtsapi32.dll", EntryPoint = "WTSFreeMemory")]
	private static extern void WTSFreeMemory(nint memory);

	[DllImport("powrprof.dll", EntryPoint = "SetSuspendState")]
	private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
	private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("advapi32.dll", EntryPoint = "OpenProcessToken")]
	private static extern bool OpenProcessToken(nint process, uint desiredAccess, out nint token);

	[DllImport("advapi32.dll", EntryPoint = "GetTokenInformation")]
	private static extern bool GetTokenInformation(nint tokenHandle, int informationClass, out uint information, int informationLength, out int returnLength);
}
