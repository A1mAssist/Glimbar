using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.App;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Glimbar.Core.Protocol;

namespace Glimbar.Services.Integrations;

internal sealed partial class BluetoothAudioRouter : IDisposable
{
	private const string _isConnectedProperty = "System.Devices.Aep.IsConnected";
	private const string _isPairedProperty = "System.Devices.Aep.IsPaired";

	private const string _containerIdPropertyName = "System.Devices.Aep.ContainerId";

	private const string _codMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";

	private const string _codMinorProperty = "System.Devices.Aep.Bluetooth.Cod.Minor";

	private const string _appearanceCategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";

	private const string _appearanceSubcategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

	private readonly Dictionary<string, DeviceInformation> _devices = new(StringComparer.OrdinalIgnoreCase);
	private readonly List<DeviceWatcher> _watchers = [];
	private readonly HashSet<DeviceWatcher> _enumerating = [];
	private bool _starting = true;
	private bool _failed;
	private bool _refreshing;
	private bool _dirty;
	private volatile bool _disposed;

	// A watcher pair belongs to one open list. Late events cannot affect the next list.
	public BluetoothAudioRouter(Action<BluetoothAudioRouter, IReadOnlyList<PairedDevice>, bool> publish)
	{
		_publish = publish;
		_ = Task.Run(() =>
		{
			StartWatcher(() => BluetoothDevice.GetDeviceSelectorFromPairingState(true));
			StartWatcher(() => BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
			lock (_watchers)
			{
				_starting = false;
				RefreshAudioDevices();
			}
		});
	}

	private readonly Action<BluetoothAudioRouter, IReadOnlyList<PairedDevice>, bool> _publish;

	private void StartWatcher(Func<string> selector)
	{
		if (_disposed) return;
		DeviceWatcher? watcher = null;
		try
		{
			watcher = DeviceInformation.CreateWatcher(selector(),
				[_isPairedProperty, _isConnectedProperty, _containerIdPropertyName, _codMajorProperty, _codMinorProperty,
					_appearanceCategoryProperty, _appearanceSubcategoryProperty], DeviceInformationKind.AssociationEndpoint);
			watcher.Added += Added;
			watcher.Updated += Updated;
			watcher.Removed += Removed;
			watcher.EnumerationCompleted += Completed;
			watcher.Stopped += Stopped;
			lock (_watchers) _enumerating.Add(watcher);
			watcher.Start();
			lock (_watchers)
			{
				if (!_disposed)
				{
					_watchers.Add(watcher);
					return;
				}
			}
		}
		catch (Exception error)
		{
			AppLogger.Log($"Bluetooth: paired devices unavailable (0x{error.HResult:X8}).");
			lock (_watchers)
			{
				_failed = true;
				if (watcher != null) _enumerating.Remove(watcher);
			}
		}
		if (watcher != null) StopWatcher(watcher);
	}

	private void StopWatcher(DeviceWatcher watcher)
	{
		try
		{
			watcher.Added -= Added;
			watcher.Updated -= Updated;
			watcher.Removed -= Removed;
			watcher.EnumerationCompleted -= Completed;
			watcher.Stopped -= Stopped;
			if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
				watcher.Stop();
		}
		catch (Exception error) when (error is InvalidOperationException or COMException)
		{
			AppLogger.Log($"Bluetooth audio watcher stop failed (0x{error.HResult:X8}).");
		}
	}

	private void Added(DeviceWatcher sender, DeviceInformation device)
	{
		lock (_watchers) _devices[device.Id] = device;
		RefreshAudioDevices();
	}

	private void Updated(DeviceWatcher sender, DeviceInformationUpdate update)
	{
		lock (_watchers)
		{
			if (!_devices.TryGetValue(update.Id, out var device)) return;
			var before = ToPairedDevice(device);
			device.Update(update);
			if (before == ToPairedDevice(device)) return;
		}
		RefreshAudioDevices();
	}

	private void Removed(DeviceWatcher sender, DeviceInformationUpdate update)
	{
		lock (_watchers) _devices.Remove(update.Id);
		RefreshAudioDevices();
	}

	private void Completed(DeviceWatcher sender, object args)
	{
		lock (_watchers) _enumerating.Remove(sender);
		RefreshAudioDevices();
	}

	private void Stopped(DeviceWatcher sender, object args)
	{
		lock (_watchers) _failed = true;
		Completed(sender, args);
	}

	// Coalesce the classic/LE enumeration and bursts of audio endpoint notifications.
	public void RefreshAudioDevices()
	{
		lock (_watchers)
		{
			if (_disposed || _starting || _enumerating.Count != 0) return;
			if (_refreshing)
			{
				_dirty = true;
				return;
			}
			_refreshing = true;
		}
		_ = Task.Run(Refresh);
	}

	private void Refresh()
	{
		try
		{
			PairedDevice[] devices;
			bool failed;
			lock (_watchers)
			{
				if (_disposed) return;
				_dirty = false;
				devices = _devices.Values.Select(ToPairedDevice).Where(d => d.HasValue).Select(d => d.GetValueOrDefault()).ToArray();
				failed = _failed;
			}
			ReadAudioEndpoints(devices);
			if (!_disposed) _publish(this, PairedDeviceMerge.Merge(devices), failed);
		}
		catch (Exception error)
		{
			AppLogger.Log($"Bluetooth: device list failed (0x{error.HResult:X8}).");
			if (!_disposed) _publish(this, [], true);
		}
		finally
		{
			lock (_watchers)
			{
				_refreshing = false;
				if (_dirty) RefreshAudioDevices();
			}
		}
	}

	private static PairedDevice? ToPairedDevice(DeviceInformation device)
	{
		var properties = device.Properties;
		if (properties.TryGetValue(_isPairedProperty, out var paired) && paired is false) return null;
		int Read(string key) => properties.TryGetValue(key, out var value) && value != null ? Convert.ToInt32(value) : -1;
		return new PairedDevice(device.Id, device.Name,
			properties.TryGetValue(_isConnectedProperty, out var state) && state is true,
			BatteryDeviceClassifier.Classify(Read(_codMajorProperty), Read(_codMinorProperty),
				Read(_appearanceCategoryProperty), Read(_appearanceSubcategoryProperty)),
			properties.TryGetValue(_containerIdPropertyName, out var value) && value is Guid id ? id : Guid.Empty);
	}

	public void Dispose()
	{
		lock (_watchers)
		{
			if (_disposed) return;
			_disposed = true;
			_ = Task.Run(() => _watchers.ForEach(StopWatcher));
		}
	}
}
