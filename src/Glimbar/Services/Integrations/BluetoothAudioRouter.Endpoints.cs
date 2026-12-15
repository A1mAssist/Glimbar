using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Glimbar.App;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Services.Integrations;

internal sealed partial class BluetoothAudioRouter
{
	public struct AudioPropertyKey
	{
		public Guid PropertySet;

		public uint PropertyId;

		public uint Flags;
	}

	[ComImport]
	[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceEnumerator
	{
		[PreserveSig]
		int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);

		[PreserveSig]
		int GetDefaultAudioEndpoint(int dataFlow, int role, out nint endpoint);

		[PreserveSig]
		int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out IMMDevice device);
	}

	[ComImport]
	[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IMMDevice
	{
		[PreserveSig]
		int Activate(ref Guid interfaceId, uint classContext, nint activationParameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
	}

	[ComImport]
	[Guid("2A07407E-6497-4A18-9787-32F79BD0D98F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceCollection
	{
		[PreserveSig]
		int GetConnectorCount(out uint count);

		[PreserveSig]
		int GetConnector(uint index, out IMMEndpoint connector);
	}

	[ComImport]
	[Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IMMEndpoint
	{
		[PreserveSig]
		int GetType(out int connectorType);

		[PreserveSig]
		int GetDataFlow(out int dataFlow);

		[PreserveSig]
		int GetConnectedTo(IMMEndpoint endpoint);

		[PreserveSig]
		int Disconnect();

		[PreserveSig]
		int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);

		[PreserveSig]
		int GetConnectedEndpoint(out IMMEndpoint endpoint);

		[PreserveSig]
		int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string connectorId);

		[PreserveSig]
		int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);
	}

	[ComImport]
	[Guid("28F54685-06FD-11D2-B27A-00A0C9223196")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPropertyStore
	{
		[PreserveSig]
		int KsProperty(ref AudioPropertyKey property, int propertySize, nint data, int dataSize, out uint bytesReturned);
	}

	private static readonly PropertyKey _containerIdProperty = new PropertyKey(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

	private const uint _clsctxAll = 23u;

	private static readonly Guid _mmDeviceEnumeratorClsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

	private static readonly Guid _audioEndpointAssociationKey = new Guid("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");

	private const uint _activeDeviceState = 1u;

	private static HashSet<Guid> ReadBatteryContainerIds()
	{
		HashSet<Guid> containerIds = new HashSet<Guid>();
		ForEachAudioEndpoint(DeviceState.Active | DeviceState.NotPresent | DeviceState.Unplugged, (string deviceId, Guid containerId) =>
		{
			containerIds.Add(containerId);
			return true;
		});
		return containerIds;
	}

	private static void ForEachAudioEndpoint(DeviceState state, Func<string, Guid, bool> visitor)
	{
		try
		{
			using MMDeviceEnumerator enumerator = new MMDeviceEnumerator();
			foreach (MMDevice endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.All, state))
			{
				using (endpoint)
				{
					if (!endpoint.Properties.Contains(_containerIdProperty) || !(endpoint.Properties[_containerIdProperty].Value is Guid containerId) || visitor(endpoint.ID, containerId))
					{
						continue;
					}
					break;
				}
			}
		}
		catch (Exception exception) when (exception is COMException or NotImplementedException or InvalidCastException)
		{
			AppLogger.Log("Bluetooth: the sound devices could not be listed: " + exception.Message);
		}
	}

	public static bool SetDeviceConnected(PairedDevice device, bool connected)
	{
		bool anyAccepted = false;
		ForEachAudioEndpoint(DeviceState.Active | DeviceState.Unplugged, (string deviceId, Guid containerId) =>
		{
			if (containerId == device.Container)
			{
				anyAccepted |= SetAudioEndpointConnected(deviceId, connected);
			}
			return true;
		});
		if (!anyAccepted)
		{
			AppLogger.Log("Bluetooth: no driver of that device took the " + (connected ? "connect" : "disconnect"));
		}
		return anyAccepted;
	}

	private static bool SetAudioEndpointConnected(string deviceId, bool connected)
	{
		try
		{
			Type? enumeratorType = Type.GetTypeFromCLSID(_mmDeviceEnumeratorClsid, throwOnError: true);
			if (enumeratorType is null || Activator.CreateInstance(enumeratorType) is not IMMDeviceEnumerator enumerator)
			{
				return false;
			}
			if (enumerator.GetDevice(deviceId, out IMMDevice endpointDevice) < 0)
			{
				return false;
			}
			Guid topologyId = typeof(IMMDeviceCollection).GUID;
			if (endpointDevice.Activate(ref topologyId, _clsctxAll, 0, out object topology) < 0)
			{
				return false;
			}
			if (((IMMDeviceCollection)topology).GetConnector(0u, out IMMEndpoint connector) < 0 || connector.GetDeviceIdConnectedTo(out string connectedDeviceId) < 0)
			{
				return false;
			}
			if (enumerator.GetDevice(connectedDeviceId, out IMMDevice connectedDevice) < 0)
			{
				return false;
			}
			Guid propertyStoreId = typeof(IPropertyStore).GUID;
			if (connectedDevice.Activate(ref propertyStoreId, _clsctxAll, 0, out object propertyStore) < 0)
			{
				return false;
			}
			AudioPropertyKey connectionProperty = new AudioPropertyKey
			{
				PropertySet = _audioEndpointAssociationKey,
				PropertyId = connected ? 0u : 1u,
				Flags = 1u
			};
			int result = ((IPropertyStore)propertyStore).KsProperty(ref connectionProperty, Marshal.SizeOf<AudioPropertyKey>(), 0, 0, out var _);
			if (result < 0)
			{
				AppLogger.Log($"Bluetooth: the audio driver refused the {(connected ? "connect" : "disconnect")} (0x{result:X8})");
			}
			return result >= 0;
		}
		catch (Exception exception) when (exception is COMException or InvalidCastException)
		{
			AppLogger.Log("Bluetooth: asking the audio driver failed: " + exception.Message);
			return false;
		}
	}
}
