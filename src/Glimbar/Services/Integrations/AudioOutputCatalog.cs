using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using NAudio.CoreAudioApi;

namespace Glimbar.Services.Integrations;

internal static class AudioOutputCatalog
{
	[ComImport]
	[Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
	private class MMDeviceEnumeratorComClass
	{
	}

	[ComImport]
	[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPolicyConfig
	{
		[PreserveSig]
		int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint mixFormat);

		[PreserveSig]
		int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool useDefaultFormat, nint deviceFormat);

		[PreserveSig]
		int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);

		[PreserveSig]
		int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint endpointFormat, nint mixFormat);

		[PreserveSig]
		int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool useDefaultPeriod, nint processingPeriod, nint minimumPeriod);

		[PreserveSig]
		int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint processingPeriod);

		[PreserveSig]
		int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint shareMode);

		[PreserveSig]
		int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint shareMode);

		[PreserveSig]
		int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool useEffectsStore, nint propertyKey, nint propertyValue);

		[PreserveSig]
		int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool useEffectsStore, nint propertyKey, nint propertyValue);

		[PreserveSig]
		int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);

		[PreserveSig]
		int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool visible);
	}

	private const int _roleConsole = 0;

	private const int _roleMultimedia = 1;

	private const int _roleCommunications = 2;

	public static IReadOnlyList<AudioOutput> ListOutputs()
	{
		return EnumerateDevices(DataFlow.Render, Role.Multimedia);
	}

	public static IReadOnlyList<AudioOutput> ListInputs()
	{
		return EnumerateDevices(DataFlow.Capture, Role.Communications);
	}

	private static IReadOnlyList<AudioOutput> EnumerateDevices(DataFlow dataFlow, Role role)
	{
		try
		{
			using MMDeviceEnumerator enumerator = new MMDeviceEnumerator();
			string defaultId;
			try
			{
				using MMDevice defaultDevice = enumerator.GetDefaultAudioEndpoint(dataFlow, role);
				defaultId = defaultDevice.ID;
			}
			catch (COMException)
			{
				defaultId = "";
			}
			List<AudioOutput> devices = new List<AudioOutput>();
			foreach (MMDevice endpoint in enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active))
			{
				using (endpoint)
				{
					string id = endpoint.ID;
					string friendlyName = endpoint.FriendlyName;
					devices.Add(new AudioOutput(id, StripDeviceSuffix(friendlyName), id == defaultId, friendlyName));
				}
			}
			return devices.OrderBy((AudioOutput output) => output.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
		}
		catch (Exception enumerationError)
		{
			AppLogger.Log($"Audio {dataFlow} devices unavailable: " + enumerationError.Message);
			return Array.Empty<AudioOutput>();
		}
	}

	public static bool SetDefaultOutput(string deviceId)
	{
		try
		{
			IPolicyConfig policy = (IPolicyConfig)new MMDeviceEnumeratorComClass();
			return (policy.SetDefaultEndpoint(deviceId, 0) == 0) & (policy.SetDefaultEndpoint(deviceId, 1) == 0) & (policy.SetDefaultEndpoint(deviceId, 2) == 0);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Default output not set: " + exception.Message);
			return false;
		}
	}

	public static string? SwitchToNextOutput()
	{
		IReadOnlyList<AudioOutput> outputs = ListOutputs();
		if (outputs.Count < 2)
		{
			return null;
		}
		int defaultIndex = outputs.ToList().FindIndex((AudioOutput audioOutput) => audioOutput.IsDefault);
		AudioOutput nextOutput = outputs[(defaultIndex + 1) % outputs.Count];
		if (!SetDefaultOutput(nextOutput.Id))
		{
			return null;
		}
		return nextOutput.Name;
	}

	private static string StripDeviceSuffix(string friendlyName)
	{
		int suffixStart = friendlyName.IndexOf(" (", StringComparison.Ordinal);
		if (suffixStart <= 0 || friendlyName.Length <= 28)
		{
			return friendlyName;
		}
		return friendlyName.Substring(0, suffixStart);
	}
}
