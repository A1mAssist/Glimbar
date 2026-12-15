using System;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Services.Integrations;

internal static class FocusAssistController
{
	[ComImport]
	[Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IQuietHoursProfile
	{
		[PreserveSig]
		int GetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] out string profileId);

		[PreserveSig]
		int SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profileId);
	}

	public const string _profileUnrestricted = "Microsoft.QuietHoursProfile.Unrestricted";

	public const string _profilePriorityOnly = "Microsoft.QuietHoursProfile.PriorityOnly";

	private static readonly Guid _quietHoursProfileClsid = new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf");

	private const ulong _quietHoursStateName = 973628810547108981uL;

	[DllImport("ntdll.dll", EntryPoint = "NtQueryWnfStateData")]
	private static extern int NtQueryWnfStateData(ref ulong stateName, nint typeId, nint scope, out uint changeStamp, out int buffer, ref uint bufferSize);

	public static int? ReadFocusAssistMode()
	{
		ulong stateName = _quietHoursStateName;
		uint bufferSize = 4u;
		if (NtQueryWnfStateData(ref stateName, 0, 0, out var _, out var mode, ref bufferSize) != 0 || bufferSize != 4 || mode < 0 || mode > 2)
		{
			return null;
		}
		return mode;
	}

	public static bool IsFocusAssistAvailable()
	{
		return ReadFocusAssistMode().HasValue;
	}

	public static bool IsFocusAssistEnabled() => ReadFocusAssistMode() is > 0;

	public static bool? ToggleFocusAssist()
	{
		bool enable = !IsFocusAssistEnabled();
		try
		{
			Type? profileType = Type.GetTypeFromCLSID(_quietHoursProfileClsid);
			if (profileType is null || Activator.CreateInstance(profileType) is not IQuietHoursProfile profile)
			{
				return null;
			}
			int result = profile.SetUserSelectedProfile(enable ? _profilePriorityOnly : _profileUnrestricted);
			if (result < 0)
			{
				AppLogger.Log($"Focus assist: put_UserSelectedProfile failed 0x{result:X8}");
				return null;
			}
			return enable;
		}
		catch (Exception exception) when (exception is COMException or InvalidCastException or MissingMethodException)
		{
			AppLogger.Log("Focus assist: " + exception.Message);
			return null;
		}
	}
}
