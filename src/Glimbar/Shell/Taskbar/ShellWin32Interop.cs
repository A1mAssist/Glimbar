using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal static class ShellWin32Interop
{
	public struct PowerBroadcastSetting
	{
		public PowerBroadcastSetting() { }
		public Guid PowerSetting = default;

		public uint DataLength = default;

		public uint Data = default;
	}

	public const uint WsChild = 1073741824u;

	public const uint WsVisible = 268435456u;

	public const uint WsClipSiblings = 67108864u;

	public const uint WsExNoRedirectionBitmap = 2097152u;

	public const uint WsExLayered = 524288u;

	public const uint WsExToolWindow = 128u;

	public const uint WsExNoActivate = 134217728u;

	public const uint WsExTransparent = 32u;

	public const uint LwaAlpha = 2u;

	public const uint WmEraseBackground = 20u;

	public const uint WmNcHitTest = 132u;

	public const uint WmDisplayChange = 126u;

	public const uint WmPowerBroadcast = 536u;

	public const uint WmWtsSessionChange = 689u;

	public const uint WmApp = 32768u;

	public const nint HtTransparent = -1;

	public const nint PbtPowerSettingChange = 32787;

	public const int WtsSessionLock = 7;

	public const int WtsSessionUnlock = 8;

	public const uint NotifyForThisSession = 0u;

	public const uint ProgmanSpawnWorkerWMessage = 1324u;

	public const uint SmtoNormal = 0u;

	public const uint SwpNoMove = 2u;

	public const uint SwpNoSize = 1u;

	public const uint SwpNoActivate = 16u;

	public const uint SwpShowWindow = 64u;

	public const uint SwpHideWindow = 128u;

	public const uint DwmwaExtendedFrameBounds = 9u;

	public static readonly Guid ConsoleDisplayStateGuid = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");

	[DllImport("user32.dll", EntryPoint = "SetParent", SetLastError = true)]
	public static extern nint SetParent(nint childWindow, nint newParent);

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
	public static extern nint SendMessageTimeoutW(nint windowHandle, uint message, nint wParam, nint lParam, uint flags, uint timeoutMs, out nint result);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWindow(nint windowHandle);

	[DllImport("user32.dll", EntryPoint = "RegisterPowerSettingNotification", SetLastError = true)]
	public static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid powerSetting, uint flags);

	[DllImport("user32.dll", EntryPoint = "UnregisterPowerSettingNotification")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool UnregisterPowerSettingNotification(nint notificationHandle);

	[DllImport("wtsapi32.dll", EntryPoint = "WTSRegisterSessionNotification")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool WTSRegisterSessionNotification(nint windowHandle, uint flags);

	[DllImport("wtsapi32.dll", EntryPoint = "WTSUnRegisterSessionNotification")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool WTSUnRegisterSessionNotification(nint windowHandle);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	public static extern int DwmGetWindowAttribute(nint windowHandle, uint attribute, out NativeRect bounds, int bufferSize);

	[DllImport("ole32.dll", EntryPoint = "CoCreateInstance")]
	public static extern int CoCreateInstance(in Guid clsid, nint outerUnknown, uint classContext, in Guid iid, out nint instance);
}
