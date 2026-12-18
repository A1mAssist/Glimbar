using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Runtime;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using Windows.Devices.Radios;

namespace Glimbar.App.Features.Connectivity;

internal sealed class DeviceConnectivityCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly WifiService _wifiService = new();
	private readonly BluetoothAudioRouter _bluetoothAudioRouter = new();
	private readonly BluetoothDeviceService _bluetoothDeviceService = new();
	private readonly ControllerBatteryService _controllerBatteryService = new();
	private readonly RadioController _bluetoothRadioController = new(RadioKind.Bluetooth);
	private readonly RadioController _wifiRadioController = new(RadioKind.WiFi);
	private readonly BatteryDeviceList _batteryDevices = new();
	private readonly NotificationRateLimiter _notificationRateLimiter = new();
	private readonly Func<double> _nowSeconds;
	private readonly Action<Action> _post;
	private readonly Action _invalidateIsland;
	private readonly Action<string, string, NoticeGlyph> _notify;
	private readonly Action<HudKind, float, string> _showHud;
	private readonly Action<string> _openPath;
	private readonly float _batteryHudSeconds;
	private Func<ControlListKind> _activeListKind = static () => ControlListKind.None;
	private WifiReading _wifiReading = new(WifiAccess.Looking, Array.Empty<WifiNetwork>());
	private IReadOnlyList<PairedDevice> _pairedDevices = Array.Empty<PairedDevice>();
	private bool _bluetoothSearching;
	private PendingPair? _pair;
	private double _nextWifiScanAt;
	private BluetoothDeviceInfo _connectedBluetoothDevice;
	private bool _started;
	private bool _disposed;

	private readonly record struct PendingPair(string Key, string Name, bool Connect, double Until);

	internal event Action? Changed;

	internal DeviceConnectivityCoordinator(
		RuntimeSettingsStore settingsStore,
		Func<double> nowSeconds,
		Action<Action> post,
		Action invalidateIsland,
		Action<string, string, NoticeGlyph> notify,
		Action<HudKind, float, string> showHud,
		Action<string> openPath,
		float batteryHudSeconds)
	{
		_settingsStore = settingsStore;
		_nowSeconds = nowSeconds;
		_post = post;
		_invalidateIsland = invalidateIsland;
		_notify = notify;
		_showHud = showHud;
		_openPath = openPath;
		_batteryHudSeconds = batteryHudSeconds;
	}

	internal bool WifiOn => _wifiRadioController.IsOn;
	internal bool WifiAvailable => _wifiRadioController.IsAvailable;
	internal bool BluetoothOn => _bluetoothRadioController.IsOn;
	internal bool BluetoothAvailable => _bluetoothRadioController.IsAvailable;
	internal WifiReading WifiReading => _wifiReading;
	internal IReadOnlyList<PairedDevice> PairedDevices => _pairedDevices;
	internal bool BluetoothSearching => _bluetoothSearching;
	internal BluetoothDeviceInfo ConnectedBluetoothDevice => _connectedBluetoothDevice;
	internal IReadOnlyList<BluetoothDeviceInfo> ConnectedBluetoothDevices => _bluetoothDeviceService.GetConnectedDevices();

	internal void AttachListContext(Func<ControlListKind> activeListKind) => _activeListKind = activeListKind;

	internal void SetConnectedBluetoothDevice(BluetoothDeviceInfo device) => _connectedBluetoothDevice = device;

	internal void StartMonitoring()
	{
		if (_started) return;
		_started = true;
		_wifiService.ReadingChanged += OnWifiReadingChanged;
		_wifiService.ConnectionFailed += OnWifiConnectionFailed;
		_bluetoothAudioRouter.DevicesChanged += OnPairedDevicesChanged;
		_bluetoothDeviceService.DeviceChanged += OnBluetoothDeviceChanged;
		_controllerBatteryService.DevicesChanged += OnControllerBatteryChanged;
		_bluetoothRadioController.RadioStateChanged += OnRadioStateChanged;
		_wifiRadioController.RadioStateChanged += OnRadioStateChanged;
		_bluetoothDeviceService.StartMonitoring();
		_controllerBatteryService.StartMonitoring();
		_bluetoothRadioController.StartMonitoring();
		_wifiRadioController.StartMonitoring();
	}

	internal IReadOnlyList<BluetoothDeviceInfo> GetBatteryDevices() =>
		_batteryDevices.Resolve(_bluetoothDeviceService.GetConnectedDevices(), _controllerBatteryService.GetDevices());

	internal void ToggleWifiPower() => _wifiRadioController.TogglePower();

	internal void ToggleBluetoothPower() => _bluetoothRadioController.TogglePower();

	internal bool? PendingConnect(string key) =>
		_pair is { } pending && pending.Key == key ? pending.Connect : null;

	internal void ToggleWifiNetwork(WifiNetwork network)
	{
		if (_pair.HasValue) return;
		if (!network.Connected && !network.JoinsAtOnce)
		{
			_openPath("ms-availablenetworks:");
			return;
		}
		_pair = new PendingPair(network.Name, network.Name, !network.Connected, _nowSeconds() + 20.3);
		if (network.Connected) _wifiService.Disconnect();
		else _wifiService.Connect(network);
		NotifyChanged();
	}

	internal void ToggleBluetoothDevice(PairedDevice device)
	{
		if (_pair.HasValue || !device.Switchable) return;
		bool shouldConnect = !device.Connected;
		_pair = new PendingPair(device.Id, device.Name, shouldConnect, _nowSeconds() + 20.3);
		NotifyChanged();
		Task.Run(() =>
		{
			if (!BluetoothAudioRouter.SetDeviceConnected(device, shouldConnect))
			{
				_post(() =>
				{
					if (_pair is { } pending && pending.Key == device.Id)
					{
						_pair = null;
						_notify(device.Name, GlimbarLocalization.Translate("Windows would not do that for this device."), NoticeGlyph.Warning);
						NotifyChanged();
					}
				});
			}
		});
	}

	internal void ResetControlList(double nowSeconds)
	{
		_nextWifiScanAt = nowSeconds + 12.07;
		_wifiReading = new WifiReading(WifiAccess.Looking, Array.Empty<WifiNetwork>());
		_pairedDevices = Array.Empty<PairedDevice>();
		_bluetoothSearching = false;
	}

	internal void CloseControlList()
	{
		_pair = null;
		_wifiService.StopMonitoring();
		_bluetoothAudioRouter.StopWatching();
	}

	internal void SyncControlListWatch(ControlListKind kind)
	{
		if (kind == ControlListKind.WiFi && _wifiRadioController.IsOn) _wifiService.StartMonitoring();
		else _wifiService.StopMonitoring();
		if (kind == ControlListKind.Bluetooth && _bluetoothRadioController.IsOn) _bluetoothAudioRouter.StartWatching();
		else _bluetoothAudioRouter.StopWatching();
	}

	internal bool Tick(double nowSeconds, ControlListKind kind)
	{
		if (kind == ControlListKind.WiFi && _wifiRadioController.IsOn && nowSeconds >= _nextWifiScanAt)
		{
			_nextWifiScanAt = nowSeconds + 12.07;
			_wifiService.RequestScan();
		}
		if (_pair is { } pending && nowSeconds >= pending.Until)
		{
			_pair = null;
			_notify(pending.Name, pending.Connect
				? GlimbarLocalization.Translate("It did not connect. See that it is switched on and no more than a room away.")
				: GlimbarLocalization.Translate("It did not disconnect."), NoticeGlyph.Warning);
			NotifyChanged();
			return true;
		}
		return false;
	}

	private void NotifyChanged()
	{
		Changed?.Invoke();
		_invalidateIsland();
	}

	private void OnWifiReadingChanged(WifiReading reading) => _post(() => ApplyWifiReading(reading));

	private void ApplyWifiReading(WifiReading reading)
	{
		if (_activeListKind() != ControlListKind.WiFi) return;
		_wifiReading = reading;
		if (_pair is { } pending &&
			reading.Networks.Any(network => network.Connected && network.Name == pending.Key) == pending.Connect)
		{
			_pair = null;
		}
		NotifyChanged();
	}

	private void OnWifiConnectionFailed(string networkKey, string message) =>
		_post(() =>
		{
			if (_pair is { } pending && pending.Key == networkKey)
			{
				_pair = null;
				_notify(networkKey, message.Length > 0 ? message : GlimbarLocalization.Translate("It did not connect."), NoticeGlyph.Warning);
				NotifyChanged();
			}
		});

	private void OnPairedDevicesChanged(IReadOnlyList<PairedDevice> devices, bool searching) =>
		_post(() =>
		{
			if (_activeListKind() != ControlListKind.Bluetooth) return;
			_pairedDevices = devices;
			_bluetoothSearching = searching;
			if (_pair is { } pending)
			{
				PairedDevice matching = devices.FirstOrDefault(device => device.Id == pending.Key);
				if (matching.Id != null && matching.Connected == pending.Connect) _pair = null;
			}
			NotifyChanged();
		});

	private void OnBluetoothDeviceChanged(BluetoothEvent bluetoothEvent, BluetoothDeviceInfo device) =>
		_post(() =>
		{
			if (bluetoothEvent == BluetoothEvent.BatteryChanged) return;
			bool canNotify = _notificationRateLimiter.TryAcquire(device.Id, Environment.TickCount64 / 1000.0);
			if (_notificationRateLimiter.RateLimited)
			{
				AppLogger.Log($"Bluetooth: {device.Name} keeps connecting and disconnecting; its notices are left out until it has been still for {15.0:0} minutes");
			}
			if (canNotify && _settingsStore.Current.ShowBluetoothHud)
			{
				_connectedBluetoothDevice = device;
				_showHud(bluetoothEvent == BluetoothEvent.Connected ? HudKind.DeviceConnected : HudKind.DeviceDisconnected,
					_batteryHudSeconds, "");
			}
		});

	private void OnControllerBatteryChanged() => _post(_invalidateIsland);

	private void OnRadioStateChanged() => _post(_invalidateIsland);

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		if (_started)
		{
			_wifiService.ReadingChanged -= OnWifiReadingChanged;
			_wifiService.ConnectionFailed -= OnWifiConnectionFailed;
			_bluetoothAudioRouter.DevicesChanged -= OnPairedDevicesChanged;
			_bluetoothDeviceService.DeviceChanged -= OnBluetoothDeviceChanged;
			_controllerBatteryService.DevicesChanged -= OnControllerBatteryChanged;
			_bluetoothRadioController.RadioStateChanged -= OnRadioStateChanged;
			_wifiRadioController.RadioStateChanged -= OnRadioStateChanged;
		}
		_bluetoothRadioController.Dispose();
		_wifiRadioController.Dispose();
		_wifiService.Dispose();
		_bluetoothAudioRouter.Dispose();
		_bluetoothDeviceService.Dispose();
		_controllerBatteryService.Dispose();
	}
}
