using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.App;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Services.Integrations;

internal sealed partial class BluetoothAudioRouter : IDisposable
{
	private const string _isConnectedProperty = "System.Devices.Aep.IsConnected";

	private const string _containerIdPropertyName = "System.Devices.Aep.ContainerId";

	private const string _codMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";

	private const string _codMinorProperty = "System.Devices.Aep.Bluetooth.Cod.Minor";

	private const string _appearanceCategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";

	private const string _appearanceSubcategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

	private static readonly TimeSpan _connectedRefreshDelay = TimeSpan.FromSeconds(2L);

	private readonly object _syncRoot = new object();

	private readonly Dictionary<string, PairedDevice> _devicesById = new Dictionary<string, PairedDevice>();

	private readonly List<DeviceWatcher> _watchers = new List<DeviceWatcher>();

	private HashSet<Guid> _batteryDeviceIds = new HashSet<Guid>();

	private int _pendingWatchers;

	private bool _running;

	public event Action<IReadOnlyList<PairedDevice>, bool>? DevicesChanged;

	public void StartWatching()
	{
		lock (_syncRoot)
		{
			if (_running)
			{
				return;
			}
			_running = true;
			_devicesById.Clear();
			_pendingWatchers = 2;
		}
		Task.Run(() =>
		{
			HashSet<Guid> containerIds = ReadBatteryContainerIds();
			lock (_syncRoot)
			{
				if (!_running)
				{
					return;
				}
				_batteryDeviceIds = containerIds;
			}
			try
			{
				StartWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(pairingState: true));
				StartWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(pairingState: true));
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Bluetooth: the paired devices could not be listed ({exception.GetType().Name}: {exception.Message})");
				lock (_syncRoot)
				{
					_pendingWatchers = 0;
				}
				NotifyDevicesChanged();
			}
		});
	}

	public void StopWatching()
	{
		DeviceWatcher[] watchersToStop;
		lock (_syncRoot)
		{
			if (!_running)
			{
				return;
			}
			_running = false;
			watchersToStop = _watchers.ToArray();
			_watchers.Clear();
		}
		Task.Run(() =>
		{
			foreach (DeviceWatcher watcher in watchersToStop)
			{
				StopWatcher(watcher);
			}
		});
	}

	private void StartWatcher(string selector)
	{
		DeviceWatcher deviceWatcher = DeviceInformation.CreateWatcher(selector, Array.AsReadOnly<string>(new string[6]
		{
			_isConnectedProperty,
			_containerIdPropertyName,
			_codMajorProperty,
			_codMinorProperty,
			_appearanceCategoryProperty,
			_appearanceSubcategoryProperty
		}), DeviceInformationKind.AssociationEndpoint);
		deviceWatcher.Added += (DeviceWatcher sender, DeviceInformation deviceInformation) =>
		{
			AddOrUpdateDevice(deviceInformation);
			NotifyDevicesChanged();
		};
		deviceWatcher.Updated += (DeviceWatcher sender, DeviceInformationUpdate deviceInformationUpdate) =>
		{
			ApplyDeviceUpdate(deviceInformationUpdate);
			NotifyDevicesChanged();
		};
		deviceWatcher.Removed += (DeviceWatcher sender, DeviceInformationUpdate deviceInformationUpdate) =>
		{
			lock (_syncRoot)
			{
				_devicesById.Remove(deviceInformationUpdate.Id);
			}
			NotifyDevicesChanged();
		};
		deviceWatcher.EnumerationCompleted += delegate
		{
			lock (_syncRoot)
			{
				_pendingWatchers--;
			}
			NotifyDevicesChanged();
		};
		lock (_syncRoot)
		{
			if (!_running)
			{
				return;
			}
			_watchers.Add(deviceWatcher);
		}
		deviceWatcher.Start();
	}

	private static void StopWatcher(DeviceWatcher watcher)
	{
		try
		{
			DeviceWatcherStatus status = watcher.Status;
			if ((uint)(status - 1) <= 1u)
			{
				watcher.Stop();
			}
		}
		catch (Exception exception) when (exception is InvalidOperationException or COMException)
		{
			AppLogger.Log($"Bluetooth audio watcher stop failed (0x{exception.HResult:X8}).");
		}
	}

	private void AddOrUpdateDevice(DeviceInformation device)
	{
		var properties = device.Properties;
		Guid containerId = properties.TryGetValue(_containerIdPropertyName, out var value) && value is Guid id ? id : Guid.Empty;
		var kind = BatteryDeviceClassifier.Classify(
			ReadIntProperty(properties, _codMajorProperty), ReadIntProperty(properties, _codMinorProperty),
			ReadIntProperty(properties, _appearanceCategoryProperty), ReadIntProperty(properties, _appearanceSubcategoryProperty));
		lock (_syncRoot)
		{
			_devicesById[device.Id] = new PairedDevice(device.Id, device.Name,
				properties.TryGetValue(_isConnectedProperty, out var state) && state is true,
				kind, containerId, _batteryDeviceIds.Contains(containerId));
		}
	}

	private void ApplyDeviceUpdate(DeviceInformationUpdate update)
	{
		bool needsRefresh;
		lock (_syncRoot)
		{
			if (!_devicesById.TryGetValue(update.Id, out var device) ||
				!update.Properties.TryGetValue(_isConnectedProperty, out var state) || state is not bool connected)
				return;
			_devicesById[update.Id] = device with { Connected = connected };
			needsRefresh = connected && !device.Switchable;
		}
		if (needsRefresh)
			Task.Run(RefreshBatteryDevices);
	}

	private async Task RefreshBatteryDevices()
	{
		await Task.Delay(_connectedRefreshDelay);
		HashSet<Guid> containerIds = ReadBatteryContainerIds();
		lock (_syncRoot)
		{
			if (!_running)
			{
				return;
			}
			_batteryDeviceIds = containerIds;
			foreach (var (id, device) in _devicesById.ToArray())
				_devicesById[id] = device with { Switchable = containerIds.Contains(device.Container) };
		}
		NotifyDevicesChanged();
	}

	private void NotifyDevicesChanged()
	{
		PairedDevice[] devices;
		bool enumerationComplete;
		lock (_syncRoot)
		{
			if (!_running)
			{
				return;
			}
			devices = _devicesById.Values.ToArray();
			enumerationComplete = _pendingWatchers <= 0;
		}
		DevicesChanged?.Invoke(PairedDeviceMerge.Merge(devices), enumerationComplete);
	}

	private static int ReadIntProperty(IReadOnlyDictionary<string, object> properties, string name)
	{
		if (!properties.TryGetValue(name, out object? value) || value == null)
		{
			return -1;
		}
		return Convert.ToInt32(value);
	}

	public void Dispose()
	{
		StopWatching();
	}
}
