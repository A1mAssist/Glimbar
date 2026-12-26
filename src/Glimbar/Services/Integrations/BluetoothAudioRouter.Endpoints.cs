using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Devices;
using NAudio.CoreAudioApi;
using Glimbar.App;
using Glimbar.Core.Protocol;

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
	private interface IDeviceTopology
	{
		[PreserveSig]
		int GetConnectorCount(out uint count);

		[PreserveSig]
		int GetConnector(uint index, out IConnector connector);
	}

	[ComImport]
	[Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IConnector
	{
		[PreserveSig]
		int GetType(out int connectorType);

		[PreserveSig]
		int GetDataFlow(out int dataFlow);

		[PreserveSig]
		int ConnectTo(IConnector endpoint);

		[PreserveSig]
		int Disconnect();

		[PreserveSig]
		int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);

		[PreserveSig]
		int GetConnectedTo(out IConnector endpoint);

		[PreserveSig]
		int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string connectorId);

		[PreserveSig]
		int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);
	}

	[ComImport]
	[Guid("28F54685-06FD-11D2-B27A-00A0C9223196")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IKsControl
	{
		[PreserveSig]
		int KsProperty(ref AudioPropertyKey property, int propertySize, nint data, int dataSize, out uint bytesReturned);
	}

	private const uint _clsctxAll = 23u;

	private static readonly Guid _mmDeviceEnumeratorClsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

	private static readonly Guid BluetoothAudioPropertySet = new Guid("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");

	private const uint KsGet = 1;
	private const uint KsBasicSupport = 0x200;

	private static void ReadAudioEndpoints(PairedDevice[] devices)
	{
		var containers = devices.Where(d => d.Container != Guid.Empty && d.Kind is BatteryDevice.Audio or BatteryDevice.Bluetooth)
			.Select(d => d.Container).ToHashSet();
		if (containers.Count == 0) return;
		var states = new Dictionary<Guid, (bool Connected, bool Supported)>();
		ForEachAudioEndpoint((id, container, active) =>
		{
			if (!containers.Contains(container)) return;
			if (states.TryGetValue(container, out var known) &&
				(known.Connected && !active || known.Connected == active && known.Supported)) return;
			states[container] = (active, RequestConnection(id, !active, probeOnly: true));
		});
		// A headset's LE control channel can stay connected after its playback profile drops.
		for (int i = 0; i < devices.Length; ++i)
		{
			if (states.TryGetValue(devices[i].Container, out var state))
				devices[i] = devices[i] with { Connected = state.Connected, Switchable = state.Supported };
		}
	}

	private static void ForEachAudioEndpoint(Action<string, Guid, bool> visit)
	{
		try
		{
			using var enumerator = new MMDeviceEnumerator();
			foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active | DeviceState.Unplugged))
			{
				using (endpoint)
				{
					Guid container = AudioOutputCatalog.GetContainer(endpoint);
					if (container != Guid.Empty)
						visit(endpoint.ID, container, endpoint.State == DeviceState.Active);
				}
			}
		}
		catch (Exception error) when (error is COMException or NotImplementedException or InvalidCastException)
		{
			AppLogger.Log($"Bluetooth: sound devices unavailable (0x{error.HResult:X8}).");
		}
	}

	public static bool SetDeviceConnected(PairedDevice device, bool connected)
	{
		if (!device.Switchable || device.Container == Guid.Empty) return false;
		bool accepted = false;
		ForEachAudioEndpoint((id, container, active) =>
		{
			if (!accepted && container == device.Container && active != connected)
				accepted = RequestConnection(id, connected, probeOnly: false);
		});
		return accepted;
	}

	private static unsafe bool RequestConnection(string deviceId, bool connect, bool probeOnly)
	{
		var acquired = new Stack<object>(6);
		try
		{
			var type = Type.GetTypeFromCLSID(_mmDeviceEnumeratorClsid, throwOnError: true);
			if (type == null || Activator.CreateInstance(type) is not IMMDeviceEnumerator enumerator) return false;
			acquired.Push(enumerator);
			if (enumerator.GetDevice(deviceId, out var endpoint) < 0) return false;
			acquired.Push(endpoint);
			Guid topologyId = typeof(IDeviceTopology).GUID;
			if (endpoint.Activate(ref topologyId, _clsctxAll, 0, out object topology) < 0) return false;
			acquired.Push(topology);
			if (((IDeviceTopology)topology).GetConnector(0, out var connector) < 0) return false;
			acquired.Push(connector);
			if (connector.GetDeviceIdConnectedTo(out string adapterId) < 0 || enumerator.GetDevice(adapterId, out var adapter) < 0) return false;
			acquired.Push(adapter);
			Guid controlId = typeof(IKsControl).GUID;
			if (adapter.Activate(ref controlId, _clsctxAll, 0, out object control) < 0) return false;
			acquired.Push(control);
			// KSPROPERTY_ONESHOT_RECONNECT / DISCONNECT are GET requests; only probe support while listing.
			AudioPropertyKey property = new()
			{
				PropertySet = BluetoothAudioPropertySet,
				PropertyId = connect ? 0u : 1u,
				Flags = probeOnly ? KsBasicSupport : KsGet
			};
			uint access = 0;
			int result = ((IKsControl)control).KsProperty(ref property, sizeof(AudioPropertyKey),
				probeOnly ? (nint)(&access) : 0, probeOnly ? sizeof(uint) : 0, out _);
			return result >= 0 && (!probeOnly || (access & KsGet) != 0);
		}
		catch (Exception error) when (error is COMException or InvalidCastException)
		{
			AppLogger.Log($"Bluetooth: audio driver request failed (0x{error.HResult:X8}).");
			return false;
		}
		finally
		{
			foreach (object instance in acquired) Marshal.ReleaseComObject(instance);
		}
	}
}
