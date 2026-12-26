using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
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
	private static readonly PropertyKey ContainerId = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
	private static int _manualSelection;
	internal static int ManualSelection => Volatile.Read(ref _manualSelection);
	internal static event Action? OutputSelected;

	internal static Guid GetContainer(MMDevice device) =>
		device.Properties.Contains(ContainerId) && device.Properties[ContainerId].Value is Guid id ? id : Guid.Empty;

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
		Interlocked.Increment(ref _manualSelection);
		bool changed = SetDefaultDevice(deviceId);
		// Selecting the current output need not produce a Core Audio notification.
		OutputSelected?.Invoke();
		return changed;
	}

	internal static bool SetDefaultInput(string deviceId) => SetDefaultDevice(deviceId);

	private static bool SetDefaultDevice(string deviceId)
	{
		try
		{
			IPolicyConfig policy = (IPolicyConfig)new MMDeviceEnumeratorComClass();
			try
			{
				return (policy.SetDefaultEndpoint(deviceId, _roleConsole) == 0) &
					(policy.SetDefaultEndpoint(deviceId, _roleMultimedia) == 0) &
					(policy.SetDefaultEndpoint(deviceId, _roleCommunications) == 0);
			}
			finally { Marshal.ReleaseComObject(policy); }
		}
		catch (Exception exception)
		{
			AppLogger.Log("Default output not set: " + exception.Message);
			return false;
		}
	}

	// Automatic playback changes must not replace a separately chosen call or console device.
	internal static bool SwitchPlayback(MMDeviceEnumerator enumerator, string? expected, string target, int selection)
	{
		try
		{
			using var console = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
			using var playback = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
			if (playback.ID != expected || selection != ManualSelection) return false;
			IPolicyConfig policy = (IPolicyConfig)new MMDeviceEnumeratorComClass();
			try
			{
				int result = policy.SetDefaultEndpoint(target, _roleMultimedia);
				if (result < 0)
				{
					AppLogger.Log($"Audio: Windows refused the automatic output change (0x{result:X8}).");
					return false;
				}
				if (console.ID == expected && selection == ManualSelection)
					policy.SetDefaultEndpoint(target, _roleConsole);
				return true;
			}
			finally { Marshal.ReleaseComObject(policy); }
		}
		catch (COMException error)
		{
			AppLogger.Log($"Audio: automatic output change failed (0x{error.HResult:X8}).");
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
