using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class KeyboardInputSender
{
	internal struct SendInputData
	{
		public uint Type;

		public SendInputUnion Data;
	}

	[StructLayout(LayoutKind.Explicit)]
	public struct SendInputUnion
	{
		[FieldOffset(0)]
		public KeyboardInput Keyboard;

		[FieldOffset(0)]
		public MouseInput Mouse;
	}

	public struct KeyboardInput
	{
		public KeyboardInput() { }
		public ushort VirtualKey;

		public ushort ScanCode = default;

		public uint Flags;

		public uint Time = default;

		public nint ExtraInfo;
	}

	public struct MouseInput
	{
		public MouseInput() { }
		public int DeltaX = default;

		public int DeltaY = default;

		public uint MouseData = default;

		public uint Flags = default;

		public uint Time = default;

		public nint ExtraInfo = default;
	}

	public const ushort LeftWindowsKey = 91;

	public const ushort ShiftKey = 16;

	public const ushort AKey = 65;

	public const ushort DKey = 68;

	public const ushort NKey = 78;

	public const ushort SKey = 83;

	public const nint ReplayMarker = 1313886286;

	private const uint KeyboardInputType = 1u;

	private const uint KeyUpFlag = 2u;

	public static bool TrySendChord(params ushort[] keys)
	{
		return SendChord(keys, 0);
	}

	public static bool TrySendMarkedChord(params ushort[] keys)
	{
		return SendChord(keys, 1313886286);
	}

	public static bool TrySendMarkedKeyEvents(params (ushort Key, bool Up)[] events)
	{
		SendInputData[] inputs = events.Select(((ushort Key, bool Up) keyStroke) => CreateKeyInput(keyStroke.Key, keyStroke.Up, 1313886286)).ToArray();
		if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<SendInputData>()) == inputs.Length)
		{
			return true;
		}
		AppLogger.Log("Keys: SendInput refused the key sequence (" + Marshal.GetLastWin32Error() + ").");
		return false;
	}

	private static bool SendChord(ushort[] keys, nint extraInfo)
	{
		SendInputData[] inputs = new SendInputData[keys.Length * 2];
		for (int index = 0; index < keys.Length; index++)
		{
			inputs[index] = CreateKeyInput(keys[index], false, extraInfo);
			inputs[keys.Length * 2 - 1 - index] = CreateKeyInput(keys[index], true, extraInfo);
		}
		if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<SendInputData>()) == inputs.Length)
		{
			return true;
		}
		AppLogger.Log("Keys: SendInput refused the key sequence (" + Marshal.GetLastWin32Error() + ").");
		return false;
	}

	private static SendInputData CreateKeyInput(ushort virtualKey, bool keyUp, nint extraInfo)
	{
		return new SendInputData
		{
			Type = KeyboardInputType,
			Data = new SendInputUnion
			{
				Keyboard = new KeyboardInput
				{
					VirtualKey = virtualKey,
					Flags = (keyUp ? KeyUpFlag : 0u),
					ExtraInfo = extraInfo
				}
			}
		};
	}

	[DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
	private static extern uint SendInput(uint eventCount, SendInputData[] inputs, int structSize);
}
