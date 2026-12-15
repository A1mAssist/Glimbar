using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Services;

namespace Glimbar.Rendering;

internal sealed class WifiService : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate void WlanNotificationCallback(nint notificationData, nint context);

	public struct Dot11Ssid
	{
		public uint Length;

		public unsafe fixed byte Bytes[32];
	}

	private struct WlanAvailableNetwork
	{
		public WlanAvailableNetwork() { }

		public unsafe fixed char ProfileName[256];

		public Dot11Ssid Ssid;

		public int BssType = default;

		public uint BssidCount = default;

		public int NetworkConnectable = default;

		public uint NotConnectableReason = default;

		public uint PhyTypeCount = default;

		public unsafe fixed int PhyTypes[8];

		public int MorePhyTypes = default;

		public uint SignalQuality = default;

		public int SecurityEnabled = default;

		public int DefaultAuthAlgorithm = default;

		public int DefaultCipherAlgorithm = default;

		public uint Flags = default;

		public uint Reserved = default;
	}

	private struct WlanNotificationData
	{
		public WlanNotificationData() { }

		public uint NotificationSource = default;

		public uint NotificationCode = default;

		public Guid InterfaceGuid = default;

		public uint DataSize = default;

		public nint DataPointer = default;
	}

	private struct WlanConnectionNotificationData
	{
		public WlanConnectionNotificationData() { }

		public int ConnectionMode = default;

		public unsafe fixed char ProfileName[256];

		public Dot11Ssid Ssid;

		public int BssType = default;

		public int SecurityEnabled = default;

		public uint ReasonCode = default;
	}

	private struct WlanConnectionParameters
	{
		public int ConnectionMode;

		public nint ProfilePointer;

		public nint SsidPointer;

		public nint DesiredBssidListPointer;

		public int BssType;

		public uint Flags;
	}

	private const uint WlanApiVersion2 = 2u;

	private const int ErrorAccessDenied = 5;

	private const int InterfaceInfoSize = 532;

	private const int InterfaceStateOffset = 528;

	private const int InterfaceStateConnected = 1;

	private const uint NotificationSourceNone = 0u;

	private const uint NotificationSourceAcm = 8u;

	private const uint AvailableNetworkConnected = 1u;

	private const uint AvailableNetworkHasProfile = 2u;

	private const int ConnectionModeProfile = 0;

	private const int ConnectionModeDiscoveryUnsecure = 3;

	private const int BssTypeInfrastructure = 1;

	private const uint AcmScanComplete = 7u;

	private const uint AcmScanFailed = 8u;

	private const uint AcmConnectionComplete = 10u;

	private const uint AcmConnectionAttemptFailed = 11u;

	private const uint AcmDisconnected = 21u;

	private const uint AcmScanListRefresh = 26u;

	private readonly object _queueLock = new object();

	private readonly WlanNotificationCallback _notificationCallback;

	private Task _pendingWork = Task.CompletedTask;

	private volatile bool _running;

	private nint _clientHandle;

	private Guid _interfaceId;

	private Dictionary<string, byte[]> _ssidBytesByName = new Dictionary<string, byte[]>(StringComparer.Ordinal);

	private string _lastLoggedError = "";

	public event Action<WifiReading>? ReadingChanged;

	public event Action<string, string>? ConnectionFailed;

	public WifiService()
	{
		_notificationCallback = OnWlanNotification;
	}

	public void StartMonitoring()
	{
		if (_running)
		{
			return;
		}
		_running = true;
		EnqueueOperation(() =>
		{
			if (_running)
			{
				if (_clientHandle == 0)
				{
					uint openResult = WlanOpenHandle(2u, 0, out _, out var clientHandle);
					if (openResult != 0)
					{
						LogErrorIfChanged($"no Wi-Fi service ({openResult})");
						ReadingChanged?.Invoke(new WifiReading(WifiAccess.Unavailable, Array.Empty<WifiNetwork>()));
						return;
					}
					_clientHandle = clientHandle;
					WlanRegisterNotification(_clientHandle, 8u, true, _notificationCallback, 0, 0, out _);
				}
				PublishReading();
				ScanNetworks();
			}
		});
	}

	public void RequestScan()
	{
		EnqueueOperation(() =>
		{
			if (_running)
			{
				ScanNetworks();
			}
		});
	}

	public void StopMonitoring()
	{
		if (!_running)
		{
			return;
		}
		_running = false;
		EnqueueOperation(() =>
		{
			if (!_running)
			{
				CloseClient();
			}
		});
	}

	public unsafe void Connect(WifiNetwork network)
	{
		EnqueueOperation(() =>
		{
			if (_clientHandle != 0 && network.JoinsAtOnce)
			{
				uint connectResult;
				fixed (char* profileName = network.Profile)
				{
					Dot11Ssid ssid = default;
					if (!network.Saved)
					{
						byte[] ssidBytes = _ssidBytesByName.TryGetValue(network.Name, out byte[]? cachedBytes)
							? cachedBytes
							: Encoding.UTF8.GetBytes(network.Name);
						CopySsidBytes(ref ssid, ssidBytes);
					}
					var connectionParameters = new WlanConnectionParameters
					{
						ConnectionMode = network.Saved ? 0 : 3,
						ProfilePointer = (nint)(network.Saved ? profileName : null),
						SsidPointer = (nint)(network.Saved ? null : &ssid),
						BssType = 1
					};
					connectResult = WlanConnect(_clientHandle, ref _interfaceId, ref connectionParameters, 0);
				}
				if (connectResult != 0)
				{
					AppLogger.Log($"Wi-Fi: Windows would not start joining ({connectResult})");
					ConnectionFailed?.Invoke(network.Name, "");
				}
			}
		});
	}

	public void Disconnect()
	{
		EnqueueOperation(() =>
		{
			if (_clientHandle != 0)
			{
				WlanDisconnect(_clientHandle, ref _interfaceId, 0);
			}
		});
	}

	private void EnqueueOperation(Action operation)
	{
		lock (_queueLock)
		{
			_pendingWork = _pendingWork.ContinueWith(delegate
			{
				try
				{
					operation();
				}
				catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
				{
					LogErrorIfChanged(exception.Message);
					ReadingChanged?.Invoke(new WifiReading(WifiAccess.Unavailable, Array.Empty<WifiNetwork>()));
				}
			}, TaskScheduler.Default);
		}
	}

	private void ScanNetworks()
	{
		if (_clientHandle != 0 && _interfaceId != Guid.Empty)
		{
			WlanScan(_clientHandle, ref _interfaceId, 0, 0, 0);
		}
	}

	private void PublishReading()
	{
		if (_clientHandle != 0 && _running)
		{
			WifiReading reading = ReadAvailableNetworks();
			if (_running)
			{
				ReadingChanged?.Invoke(reading);
			}
		}
	}

	private unsafe WifiReading ReadAvailableNetworks()
	{
		if (!TrySelectInterface())
		{
			return new WifiReading(WifiAccess.NoAdapter, Array.Empty<WifiNetwork>());
		}
		uint listResult = WlanGetAvailableNetworkList(_clientHandle, ref _interfaceId, 0u, 0, out var networkList);
		switch (listResult)
		{
			case 5u:
				return new WifiReading(WifiAccess.Denied, Array.Empty<WifiNetwork>());
			default:
				{
					LogErrorIfChanged($"no list of networks (0x{listResult:X8})");
					return new WifiReading(WifiAccess.Unavailable, Array.Empty<WifiNetwork>());
				}
			case 0u:
				try
				{
					int networkCount = *(int*)networkList;
					List<WifiNetwork> networks = new List<WifiNetwork>(networkCount);
					Dictionary<string, byte[]> ssidBytesByName = new Dictionary<string, byte[]>(StringComparer.Ordinal);
					WlanAvailableNetwork* network = (WlanAvailableNetwork*)(networkList + 8);
					int networkIndex = 0;
					while (networkIndex < networkCount)
					{
						byte[] ssidBytes = new ReadOnlySpan<byte>(&network->Ssid.Bytes[0], (int)Math.Min(network->Ssid.Length, 32u)).ToArray();
						string name = Encoding.UTF8.GetString(ssidBytes);
						ssidBytesByName[name] = ssidBytes;
						networks.Add(new WifiNetwork(name, (int)network->SignalQuality, network->SecurityEnabled != 0, (network->Flags & 1) != 0, ((network->Flags & 2) != 0) ? new string(&network->ProfileName[0]) : ""));
						networkIndex++;
						network++;
					}
					_ssidBytesByName = ssidBytesByName;
					return new WifiReading(WifiAccess.Ready, WifiNetworkRanking.Rank(networks));
				}
				finally
				{
					WlanFreeMemory(networkList);
				}
		}
	}

	private unsafe bool TrySelectInterface()
	{
		_interfaceId = Guid.Empty;
		if (WlanEnumInterfaces(_clientHandle, 0, out var interfaceList) != 0)
		{
			return false;
		}
		try
		{
			int interfaceCount = *(int*)interfaceList;
			for (int index = 0; index < interfaceCount; index++)
			{
				nint entry = interfaceList + 8 + index * 532;
				bool connected = *(int*)(entry + 528) == 1;
				if ((_interfaceId == Guid.Empty) | connected)
				{
					_interfaceId = *(Guid*)entry;
				}
				if (connected)
				{
					break;
				}
			}
			return _interfaceId != Guid.Empty;
		}
		finally
		{
			WlanFreeMemory(interfaceList);
		}
	}

	private unsafe void OnWlanNotification(nint notificationData, nint context)
	{
		if (!_running || notificationData == 0)
		{
			return;
		}
		WlanNotificationData* notification = (WlanNotificationData*)notificationData;
		if (notification->NotificationSource != 8)
		{
			return;
		}
		switch (notification->NotificationCode)
		{
			case 7u:
			case 8u:
			case 21u:
			case 26u:
				EnqueueOperation(PublishReading);
				break;
			case 10u:
			case 11u:
				if (notification->DataPointer != 0 && notification->DataSize >= sizeof(WlanConnectionNotificationData))
				{
					WlanConnectionNotificationData* connection = (WlanConnectionNotificationData*)notification->DataPointer;
					uint reasonCode = connection->ReasonCode;
					string networkName = Encoding.UTF8.GetString(&connection->Ssid.Bytes[0], (int)Math.Min(connection->Ssid.Length, 32u));
					if (reasonCode != 0)
					{
						EnqueueOperation(() =>
						{
							ConnectionFailed?.Invoke(networkName, GetConnectionFailureReason(reasonCode));
						});
					}
				}
				EnqueueOperation(PublishReading);
				break;
		}
	}

	private unsafe static string GetConnectionFailureReason(uint reasonCode)
	{
		char* message = stackalloc char[512];
		if (WlanReasonCodeToString(reasonCode, 512, message, 0) != 0)
		{
			return "";
		}
		return new string(message).Trim();
	}

	private unsafe static void CopySsidBytes(ref Dot11Ssid ssid, byte[] bytes)
	{
		ssid.Length = (uint)Math.Min(bytes.Length, 32);
		for (int index = 0; index < ssid.Length; index++)
		{
			ssid.Bytes[index] = bytes[index];
		}
	}

	private void CloseClient()
	{
		if (_clientHandle != 0)
		{
			WlanRegisterNotification(_clientHandle, 0u, true, null, 0, 0, out var _);
			WlanCloseHandle(_clientHandle, 0);
			_clientHandle = 0;
		}
	}

	private void LogErrorIfChanged(string message)
	{
		if (_lastLoggedError != message)
		{
			_lastLoggedError = message;
			AppLogger.Log("Wi-Fi: " + message);
		}
	}

	public void Dispose()
	{
		StopMonitoring();
	}

	[DllImport("wlanapi.dll", EntryPoint = "WlanOpenHandle")]
	private static extern uint WlanOpenHandle(uint clientVersion, nint reserved, out uint negotiatedVersion, out nint clientHandle);

	[DllImport("wlanapi.dll", EntryPoint = "WlanCloseHandle")]
	private static extern uint WlanCloseHandle(nint clientHandle, nint reserved);

	[DllImport("wlanapi.dll", EntryPoint = "WlanEnumInterfaces")]
	private static extern uint WlanEnumInterfaces(nint clientHandle, nint reserved, out nint interfaceList);

	[DllImport("wlanapi.dll", EntryPoint = "WlanScan")]
	private static extern uint WlanScan(nint clientHandle, ref Guid interfaceId, nint ssid, nint informationElements, nint reserved);

	[DllImport("wlanapi.dll", EntryPoint = "WlanGetAvailableNetworkList")]
	private static extern uint WlanGetAvailableNetworkList(nint clientHandle, ref Guid interfaceId, uint flags, nint reserved, out nint networkList);

	[DllImport("wlanapi.dll", EntryPoint = "WlanConnect")]
	private static extern uint WlanConnect(nint clientHandle, ref Guid interfaceId, ref WlanConnectionParameters parameters, nint reserved);

	[DllImport("wlanapi.dll", EntryPoint = "WlanDisconnect")]
	private static extern uint WlanDisconnect(nint clientHandle, ref Guid interfaceId, nint reserved);

	[DllImport("wlanapi.dll", EntryPoint = "WlanRegisterNotification")]
	private static extern uint WlanRegisterNotification(nint clientHandle, uint sources, bool ignoreDuplicates, WlanNotificationCallback? callback, nint context, nint reserved, out uint previousSources);

	[DllImport("wlanapi.dll", EntryPoint = "WlanReasonCodeToString")]
	private unsafe static extern uint WlanReasonCodeToString(uint reasonCode, int bufferSize, char* buffer, nint reserved);

	[DllImport("wlanapi.dll", EntryPoint = "WlanFreeMemory")]
	private static extern void WlanFreeMemory(nint memory);
}
