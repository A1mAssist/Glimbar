using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Services.Integrations;

public sealed class BluetoothDeviceService : IDisposable
{
	private const string _batteryPercentageProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

	private const string _itemNameProperty = "System.ItemNameDisplay";

	private const string _isPairedProperty = "System.Devices.Aep.IsPaired";

	private const string _codMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";

	private const string _codMinorProperty = "System.Devices.Aep.Bluetooth.Cod.Minor";

	private const string _appearanceCategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";

	private const string _appearanceSubcategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

	private const string _containerIdProperty = "System.Devices.Aep.ContainerId";

	private const int _audioMajorClass = 4;

	private static readonly TimeSpan _batteryRetryInterval = TimeSpan.FromMinutes(10L);

	private static readonly TimeSpan _batteryRefreshInterval = TimeSpan.FromMinutes(2L);

	private readonly Dictionary<string, BluetoothDeviceInfo> _devicesById = new Dictionary<string, BluetoothDeviceInfo>();
	private volatile IReadOnlyList<BluetoothDeviceInfo>? _connectedDevices;

	private readonly DeckStrangerDirectory _strangerDirectory = new DeckStrangerDirectory();

	private readonly HashSet<string> _batteryCandidates = new HashSet<string>();

	private readonly HashSet<string> _batteryReadInFlight = new HashSet<string>();

	private readonly HashSet<string> _batteryReadFailed = new HashSet<string>();

	private readonly KeyedCooldownGate _batteryRetryGate = new KeyedCooldownGate(_batteryRetryInterval.TotalSeconds - 30.0);

	private readonly List<Action> _stopWatchers = new(2);

	private readonly object _syncRoot = new object();
	private bool _disposed;

	private int _watcherStartCount;

	private Timer? _batteryTimer;

	private PeripheralBatteryMonitor? _appleBatteryMonitor;

	private readonly Dictionary<string, Guid> _containerIds = new Dictionary<string, Guid>();

	private readonly HashSet<string> _batteryLookupInFlight = new HashSet<string>();

	private readonly HashSet<string> _batteryValuePending = new HashSet<string>();

	private readonly HashSet<string> _batteryMissingLogged = new HashSet<string>();

	private Timer? _deviceRefreshTimer;

	private readonly HashSet<string> _broadcastBatteryIds = new HashSet<string>();

	public event Action<BluetoothEvent, BluetoothDeviceInfo>? DeviceChanged;

	private readonly HashSet<string> _batteryReadSucceeded = new HashSet<string>();

	public IReadOnlyList<BluetoothDeviceInfo> GetConnectedDevices()
	{
		if (_connectedDevices is { } snapshot)
		{
			return snapshot;
		}
		lock (_syncRoot)
		{
			return _connectedDevices ??= Array.AsReadOnly(_devicesById.Values.ToArray());
		}
	}

	private void StoreDeviceLocked(BluetoothDeviceInfo device)
	{
		_devicesById[device.Id] = device;
		_connectedDevices = null;
	}

	public void StartMonitoring()
	{
		lock (_stopWatchers)
		{
			if (_disposed || _stopWatchers.Count != 0) return;
			StartMonitoringCore();
		}
	}

	private void StartMonitoringCore()
	{
		try
		{
			StartWatcher(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), false);
			StartWatcher(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), true);
			_batteryTimer = new Timer(delegate
			{
				ReadGattBatteries();
			}, null, _batteryRetryInterval, _batteryRetryInterval);
			_deviceRefreshTimer = new Timer(delegate
			{
				RefreshMissingBatteries();
			}, null, _batteryRefreshInterval, _batteryRefreshInterval);
			_appleBatteryMonitor = new PeripheralBatteryMonitor(() => GetSingleAppleDevice().HasValue, ApplyAppleBattery);
		}
		catch (Exception exception)
		{
			AppLogger.Log("BluetoothService unavailable: " + exception.Message);
		}
	}

	private void StartWatcher(string selector, bool isLowEnergy)
	{
		DeviceWatcher deviceWatcher = DeviceInformation.CreateWatcher(selector, Array.AsReadOnly<string>(new string[8]
		{
			"{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2",
			"System.ItemNameDisplay",
			"System.Devices.Aep.IsPaired",
			"System.Devices.Aep.Bluetooth.Cod.Major",
			"System.Devices.Aep.Bluetooth.Cod.Minor",
			"System.Devices.Aep.Bluetooth.Le.Appearance.Category",
			"System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory",
			"System.Devices.Aep.ContainerId"
		}), DeviceInformationKind.AssociationEndpoint);
		void Added(DeviceWatcher sender, DeviceInformation device) =>
			UpdateDevice(device.Id, device.Name, device.Properties, true, isLowEnergy);
		void Updated(DeviceWatcher sender, DeviceInformationUpdate device) =>
			UpdateDevice(device.Id, null, device.Properties, false, isLowEnergy);
		void Removed(DeviceWatcher sender, DeviceInformationUpdate device) => RemoveDevice(device.Id);
		void Completed(DeviceWatcher sender, object args) => Interlocked.Decrement(ref _watcherStartCount);
		void Unsubscribe()
		{
			deviceWatcher.Added -= Added;
			deviceWatcher.Updated -= Updated;
			deviceWatcher.Removed -= Removed;
			deviceWatcher.EnumerationCompleted -= Completed;
		}
		Interlocked.Increment(ref _watcherStartCount);
		try
		{
			deviceWatcher.Added += Added;
			deviceWatcher.Updated += Updated;
			deviceWatcher.Removed += Removed;
			deviceWatcher.EnumerationCompleted += Completed;
			deviceWatcher.Start();
		}
		catch
		{
			Interlocked.Decrement(ref _watcherStartCount);
			Unsubscribe();
			throw;
		}
		_stopWatchers.Add(() =>
		{
			try { Unsubscribe(); }
			finally { deviceWatcher.Stop(); }
		});
	}

	private bool IsInitialEnumerationPending()
	{
		return Volatile.Read(in _watcherStartCount) > 0;
	}

	private void UpdateDevice(string deviceId, string? name, IReadOnlyDictionary<string, object> properties, bool isNew, bool isLowEnergy)
	{
		BluetoothEvent? bluetoothEvent = null;
		BluetoothDeviceInfo device;
		bool shouldReadGatt;
		bool shouldQueryNodes;
		lock (_syncRoot)
		{
			if (_disposed) return;
			_devicesById.TryGetValue(deviceId, out BluetoothDeviceInfo previous);
			bool? isPaired = (properties.TryGetValue("System.Devices.Aep.IsPaired", out object? pairedProperty) ? (pairedProperty as bool?) : ((bool?)null));
			bool logUnpaired = isPaired == false && previous.Id == null && _strangerDirectory.IsUnknown(deviceId);
			var merged = _strangerDirectory.Merge(deviceId, name, properties, isPaired, previous.Id != null);
			if (merged is null)
			{
				if (logUnpaired)
				{
					AppLogger.Log("Bluetooth: " + (name ?? "a device") + " is connected but not paired with this PC: left out");
				}
				return;
			}
			(name, properties) = merged.Value;
			string displayName = name ?? (properties.TryGetValue("System.ItemNameDisplay", out object? nameProperty) ? (nameProperty as string) : null) ?? previous.Name ?? "Bluetooth device";
			int? reportedLevel = JsonIntReader.TryReadLevel(properties.TryGetValue("{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", out object? batteryProperty) ? batteryProperty : null);
			if (reportedLevel.HasValue)
			{
				_batteryValuePending.Remove(deviceId);
			}
			int? batteryPercent = reportedLevel ?? previous.BatteryPercent;
			if (properties.TryGetValue("System.Devices.Aep.ContainerId", out object? containerProperty) && containerProperty is Guid containerId && containerId != Guid.Empty)
			{
				_containerIds[deviceId] = containerId;
			}
			int majorClass = (properties.TryGetValue("System.Devices.Aep.Bluetooth.Cod.Major", out object? majorProperty) ? Convert.ToInt32(majorProperty) : (-1));
			bool isAudio = majorClass == 4 || previous.IsAudio;
			BatteryDevice batteryDevice = ((previous.Id != null && previous.Kind != BatteryDevice.Bluetooth) ? previous.Kind : ClassifyBatteryDevice(majorClass, properties));
			device = new BluetoothDeviceInfo(deviceId, displayName, batteryPercent, isAudio, batteryDevice);
			bool firstSeen = previous.Id == null;
			if (isLowEnergy && !batteryPercent.HasValue)
			{
				if (_batteryRetryGate.GetPendingLevel(deviceId, GetUptimeSeconds()) is int pendingPercent)
				{
					_batteryReadSucceeded.Add(deviceId);
					batteryPercent = pendingPercent;
					device.BatteryPercent = batteryPercent;
				}
			}
			if (device != previous)
			{
				StoreDeviceLocked(device);
			}
			if (isLowEnergy)
			{
				_batteryCandidates.Add(deviceId);
			}
			shouldReadGatt = isLowEnergy && !batteryPercent.HasValue && !_batteryReadFailed.Contains(deviceId) && !_batteryReadInFlight.Contains(deviceId) && _batteryRetryGate.IsReady(deviceId, GetUptimeSeconds());
			shouldQueryNodes = !batteryPercent.HasValue && _containerIds.ContainsKey(deviceId) && !_batteryLookupInFlight.Contains(deviceId);
			if (!IsInitialEnumerationPending())
			{
				if (firstSeen | isNew)
				{
					bluetoothEvent = BluetoothEvent.Connected;
				}
				else if (batteryPercent != previous.BatteryPercent)
				{
					bluetoothEvent = BluetoothEvent.BatteryChanged;
				}
			}
		}
		if (bluetoothEvent is { } change)
		{
			DeviceChanged?.Invoke(change, device);
		}
		if (bluetoothEvent == BluetoothEvent.Connected && IsAppleAudioDevice(device) && !device.BatteryPercent.HasValue)
		{
			_appleBatteryMonitor?.Start();
		}
		if (shouldReadGatt)
		{
			_ = ReadGattBattery(deviceId);
		}
		if (shouldQueryNodes)
		{
			_ = ReadBatteryFromDeviceNodes(deviceId);
		}
	}

	private void RefreshMissingBatteries()
	{
		string[] array;
		lock (_syncRoot)
		{
			if (_disposed) return;
			array = _containerIds.Keys.Where((string deviceId) => _devicesById.TryGetValue(deviceId, out BluetoothDeviceInfo value) && !_batteryLookupInFlight.Contains(deviceId) && (!value.BatteryPercent.HasValue || _batteryValuePending.Contains(deviceId))).ToArray();
		}
		foreach (string deviceId in array)
		{
			_ = ReadBatteryFromDeviceNodes(deviceId);
		}
	}

	private async Task ReadBatteryFromDeviceNodes(string deviceId)
	{
		Guid containerId;
		lock (_syncRoot)
		{
			if (_disposed || !_containerIds.TryGetValue(deviceId, out containerId) || !_batteryLookupInFlight.Add(deviceId))
			{
				return;
			}
		}
		int? batteryPercent = null;
		int nodeCount = 0;
		try
		{
			DeviceInformationCollection nodes = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{containerId}}}\"", ["{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2"], DeviceInformationKind.Device);
			nodeCount = nodes.Count;
			batteryPercent = JsonIntReader.FirstLevel(nodes.Select((DeviceInformation deviceInformation) => (!deviceInformation.Properties.TryGetValue("{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", out var levelProperty)) ? null : levelProperty));
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Bluetooth battery: looking at a device's nodes failed ({exception.GetType().Name}: {exception.Message})");
		}
		BluetoothDeviceInfo updatedDevice;
		lock (_syncRoot)
		{
			_batteryLookupInFlight.Remove(deviceId);
			if (_disposed || !_devicesById.TryGetValue(deviceId, out BluetoothDeviceInfo currentDevice))
			{
				return;
			}
			if (!batteryPercent.HasValue)
			{
				if (!currentDevice.BatteryPercent.HasValue && _batteryMissingLogged.Add(deviceId))
				{
					AppLogger.Log($"Bluetooth battery: Windows keeps no level for {currentDevice.Name} ({nodeCount} of its nodes looked at)");
				}
				return;
			}
			if ((currentDevice.BatteryPercent.HasValue && !_batteryValuePending.Contains(deviceId)) || currentDevice.BatteryPercent == batteryPercent)
			{
				return;
			}
			if (_batteryValuePending.Add(deviceId))
			{
				AppLogger.Log($"Bluetooth battery: {currentDevice.Name} from its device nodes: {batteryPercent}%");
			}
			updatedDevice = currentDevice;
			updatedDevice.BatteryPercent = batteryPercent;
			StoreDeviceLocked(updatedDevice);
		}
		DeviceChanged?.Invoke(BluetoothEvent.BatteryChanged, updatedDevice);
	}

	private static BatteryDevice ClassifyBatteryDevice(int majorClass, IReadOnlyDictionary<string, object> properties)
	{
		return BatteryDeviceClassifier.Classify(majorClass, ReadIntProperty(properties, "System.Devices.Aep.Bluetooth.Cod.Minor"), ReadIntProperty(properties, "System.Devices.Aep.Bluetooth.Le.Appearance.Category"), ReadIntProperty(properties, "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory"));
	}

	private static double GetUptimeSeconds()
	{
		return (double)Environment.TickCount64 / 1000.0;
	}

	private static int ReadIntProperty(IReadOnlyDictionary<string, object> properties, string name)
	{
		if (!properties.TryGetValue(name, out object? value) || value == null)
		{
			return -1;
		}
		return Convert.ToInt32(value);
	}

	private void ReadGattBatteries()
	{
		string[] array;
		lock (_syncRoot)
		{
			if (_disposed) return;
			array = _batteryCandidates.Where((string deviceId) => _devicesById.TryGetValue(deviceId, out BluetoothDeviceInfo value) && !_batteryReadFailed.Contains(deviceId) && !_batteryReadInFlight.Contains(deviceId) && (!value.BatteryPercent.HasValue || _batteryReadSucceeded.Contains(deviceId)) && _batteryRetryGate.IsReady(deviceId, GetUptimeSeconds())).ToArray();
		}
		foreach (string deviceId in array)
		{
			_ = ReadGattBattery(deviceId);
		}
	}

	private async Task ReadGattBattery(string deviceId)
	{
		lock (_syncRoot)
		{
			if (_disposed || !_batteryReadInFlight.Add(deviceId))
			{
				return;
			}
			_batteryRetryGate.Record(deviceId, GetUptimeSeconds());
		}
		int? batteryPercent = null;
		bool markReadFailed = false;
		try
		{
			using BluetoothLEDevice bleDevice = await BluetoothLEDevice.FromIdAsync(deviceId);
			if (bleDevice is null)
			{
				markReadFailed = true;
			}
			else
			{
				GattDeviceServicesResult serviceResult = await bleDevice.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached);
				if (serviceResult.Status != GattCommunicationStatus.Success || serviceResult.Services.Count == 0)
				{
					markReadFailed = true;
				}
				else
				{
					using GattDeviceService batteryService = serviceResult.Services[0];
					// Release unused services before any subsequent operation can fail.
					for (int i = 1; i < serviceResult.Services.Count; ++i) serviceResult.Services[i].Dispose();
					GattCharacteristicsResult characteristics = await batteryService.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached);
					if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count == 0)
					{
						markReadFailed = true;
					}
					else
					{
						GattReadResult reading = await characteristics.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached);
						if (reading.Status == GattCommunicationStatus.Success && reading.Value.Length >= 1)
						{
							using var reader = DataReader.FromBuffer(reading.Value);
							byte reportedLevel = reader.ReadByte();
							if (reportedLevel <= 100)
							{
								batteryPercent = reportedLevel;
							}
						}
						else
						{
							markReadFailed = reading.Status == GattCommunicationStatus.AccessDenied;
						}
					}
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Bluetooth battery: reading the Battery service failed ({exception.GetType().Name}: {exception.Message})");
		}
		BluetoothDeviceInfo updatedDevice;
		lock (_syncRoot)
		{
			_batteryReadInFlight.Remove(deviceId);
			if (_disposed) return;
			if (markReadFailed)
			{
				_batteryReadFailed.Add(deviceId);
			}
			if (batteryPercent is int level)
			{
				_batteryRetryGate.RecordLevel(deviceId, level, GetUptimeSeconds());
			}
			if (!batteryPercent.HasValue || !_devicesById.TryGetValue(deviceId, out BluetoothDeviceInfo currentDevice) || currentDevice.BatteryPercent == batteryPercent)
			{
				return;
			}
			bool firstSuccess = _batteryReadSucceeded.Add(deviceId);
			updatedDevice = currentDevice;
			updatedDevice.BatteryPercent = batteryPercent;
			StoreDeviceLocked(updatedDevice);
			if (firstSuccess)
			{
				AppLogger.Log($"Bluetooth battery: {currentDevice.Name} gives its own level: {batteryPercent}%");
			}
		}
		DeviceChanged?.Invoke(BluetoothEvent.BatteryChanged, updatedDevice);
	}

	private static bool IsAppleAudioDevice(BluetoothDeviceInfo device)
	{
		if (!device.Name.Contains("Beats", StringComparison.OrdinalIgnoreCase))
		{
			return device.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private BluetoothDeviceInfo? GetSingleAppleDevice()
	{
		lock (_syncRoot)
		{
			if (_disposed) return null;
			BluetoothDeviceInfo? single = null;
			foreach (var device in _devicesById.Values)
			{
				if (!IsAppleAudioDevice(device)) continue;
				if (single.HasValue || (device.BatteryPercent.HasValue && !_broadcastBatteryIds.Contains(device.Id))) return null;
				single = device;
			}
			return single;
		}
	}

	private void ApplyAppleBattery(AppleBattery battery)
	{
		BluetoothDeviceInfo updatedDevice;
		lock (_syncRoot)
		{
			if (battery.Level is not int batteryPercent || GetSingleAppleDevice() is not { } currentDevice ||
				(currentDevice.BatteryPercent == batteryPercent && currentDevice.Charging == battery.Charging))
			{
				return;
			}
			if (_broadcastBatteryIds.Add(currentDevice.Id))
			{
				AppLogger.Log($"Bluetooth battery: {currentDevice.Name} from its broadcast (model 0x{battery.Model:X4}): {batteryPercent}%");
			}
			updatedDevice = currentDevice;
			updatedDevice.BatteryPercent = batteryPercent;
			updatedDevice.Charging = battery.Charging;
			StoreDeviceLocked(updatedDevice);
		}
		DeviceChanged?.Invoke(BluetoothEvent.BatteryChanged, updatedDevice);
	}

	private void RemoveDevice(string deviceId)
	{
		BluetoothDeviceInfo value;
		lock (_syncRoot)
		{
			if (_disposed) return;
			_batteryCandidates.Remove(deviceId);
			_batteryReadFailed.Remove(deviceId);
			_batteryReadSucceeded.Remove(deviceId);
			_broadcastBatteryIds.Remove(deviceId);
			_containerIds.Remove(deviceId);
			_batteryValuePending.Remove(deviceId);
			_batteryMissingLogged.Remove(deviceId);
			_strangerDirectory.Remove(deviceId);
			if (!_devicesById.Remove(deviceId, out value))
			{
				return;
			}
			_connectedDevices = null;
			if (IsInitialEnumerationPending())
			{
				return;
			}
		}
		DeviceChanged?.Invoke(BluetoothEvent.Disconnected, value);
	}

	public void Dispose()
	{
		lock (_stopWatchers)
		lock (_syncRoot)
		{
			if (_disposed) return;
			_disposed = true;
		}
		_batteryTimer?.Dispose();
		_deviceRefreshTimer?.Dispose();
		_appleBatteryMonitor?.Dispose();
		foreach (var stop in _stopWatchers)
		{
			try
			{
				stop();
			}
			catch (Exception error)
			{
				AppLogger.Log($"Bluetooth device watcher stop failed (0x{error.HResult:X8}).");
			}
		}
		_stopWatchers.Clear();
	}
}
