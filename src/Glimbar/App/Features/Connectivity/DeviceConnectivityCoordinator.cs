using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Devices;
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
	private const double WifiScanInterval = 12.07;
	private BluetoothAudioRouter? _bluetoothAudioRouter;
	private readonly HashSet<string> _manageInWindows = new(StringComparer.OrdinalIgnoreCase);
	private BluetoothDeviceService _bluetoothDeviceService = new();
	private readonly ControllerBatteryService _controllerBatteryService = new();
	private readonly RadioController _bluetoothRadioController = new(RadioKind.Bluetooth);
	private readonly RadioController _wifiRadioController = new(RadioKind.WiFi);
	private readonly BatteryDeviceList _batteryDevices = new();
	private readonly PeripheralBatteryAlertPolicy _batteryAlerts = new();
	private UsbDeviceWatcher? _usbWatcher;
	private readonly NotificationRateLimiter _notificationRateLimiter = new();
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _post;
	private readonly NotificationCoordinator _notifications;
	private readonly HudCoordinator _hud;
	private readonly float _batteryHudSeconds;
	private DisplayCoordinator _display = null!;
	private Func<ControlListKind> _activeListKind = static () => ControlListKind.None;
	private WifiReading _wifiReading = new(WifiAccess.Looking, Array.Empty<WifiNetwork>());
	private event Action<WifiReading>? TrayWifiChanged;
	private event Action? TrayWifiFailed;
	private event Action? TrayBluetoothChanged;
	private bool BluetoothListOpen => TrayBluetoothChanged != null || _activeListKind() == ControlListKind.Bluetooth;
	private IReadOnlyList<PairedDevice> _pairedDevices = Array.Empty<PairedDevice>();
	private PendingPair? _pair;
	private double _nextWifiScanAt;
	private BluetoothDeviceInfo _connectedBluetoothDevice;
	private bool _started;
	private bool _disposed;

	private readonly record struct PendingPair(string Key, string Name, bool Connect, double Until, bool Bluetooth);

	internal event Action? Changed;

	internal DeviceConnectivityCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> post,
		NotificationCoordinator notifications,
		HudCoordinator hud,
		float batteryHudSeconds)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_post = post;
		_notifications = notifications;
		_hud = hud;
		_batteryHudSeconds = batteryHudSeconds;
	}

	internal void AttachDisplay(DisplayCoordinator display) => _display = display;

	private void InvalidateIsland() => _display.InvalidateIsland();

	internal bool WifiOn => _wifiRadioController.IsOn;
	internal bool WifiAvailable => _wifiRadioController.IsAvailable;
	internal bool BluetoothOn => _bluetoothRadioController.IsOn;
	internal bool BluetoothAvailable => _bluetoothRadioController.IsAvailable;
	internal WifiReading WifiReading => _wifiReading;
	internal IReadOnlyList<PairedDevice> PairedDevices => _pairedDevices;
	internal bool BluetoothSearching { get; private set; }
	internal bool BluetoothListFailed { get; private set; }
	internal bool CanToggleBluetooth => _bluetoothRadioController.CanToggle;
	internal bool BluetoothBusy => _pair.HasValue;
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
		_bluetoothDeviceService.DeviceChanged += OnBluetoothDeviceChanged;
		_bluetoothDeviceService.DevicesEnumerated += OnBluetoothDevicesEnumerated;
		_controllerBatteryService.DevicesChanged += OnControllerBatteryChanged;
		_bluetoothRadioController.RadioStateChanged += OnBluetoothRadioStateChanged;
		_wifiRadioController.RadioStateChanged += OnRadioStateChanged;
		_bluetoothDeviceService.StartMonitoring();
		_controllerBatteryService.StartMonitoring();
		_bluetoothRadioController.StartMonitoring();
		_wifiRadioController.StartMonitoring();
		_usbWatcher = new UsbDeviceWatcher();
		_usbWatcher.VolumeChanged += OnUsbVolumeChanged;
	}

	internal void ResumeMonitoring()
	{
		if (_disposed || !_started) return;
		_bluetoothRadioController.StartMonitoring();
		if (BluetoothListOpen)
		{
			CloseBluetoothList();
			SyncBluetoothList();
			NotifyChanged();
		}
		var previous = _bluetoothDeviceService;
		_ = Task.Run(() =>
		{
			if (!previous.NeedsRebind()) return;
			_post(() =>
			{
				if (_disposed || previous != _bluetoothDeviceService) return;
				previous.DeviceChanged -= OnBluetoothDeviceChanged;
				previous.DevicesEnumerated -= OnBluetoothDevicesEnumerated;
				var replacement = _bluetoothDeviceService = new BluetoothDeviceService();
				replacement.DeviceChanged += OnBluetoothDeviceChanged;
				replacement.DevicesEnumerated += OnBluetoothDevicesEnumerated;
				_ = Task.Run(() =>
				{
					previous.Dispose();
					replacement.StartMonitoring();
				});
			});
		});
	}

	internal IReadOnlyList<BluetoothDeviceInfo> GetBatteryDevices() =>
		_batteryDevices.Resolve(_bluetoothDeviceService.GetBatteryDevicesSnapshot(), _controllerBatteryService.GetDevices());

	internal void ToggleWifiPower() => _wifiRadioController.TogglePower();

	internal void ToggleBluetoothPower()
	{
		if (!CanToggleBluetooth)
		{
			NotificationCoordinator.OpenPath("ms-settings:bluetooth");
			return;
		}
		_bluetoothRadioController.TogglePower(() => _post(() =>
		{
			if (_disposed) return;
			_notifications.Show(GlimbarLocalization.Translate("Bluetooth"),
				GlimbarLocalization.Translate("Windows couldn't switch Bluetooth. Check Bluetooth settings."), null, 0f, NoticeGlyph.Warning);
			NotifyChanged();
		}));
	}

	internal bool? PendingConnect(string key, bool bluetooth = false) =>
		_pair is { } pending && pending.Bluetooth == bluetooth && pending.Key == key ? pending.Connect : null;

	internal void ToggleWifiNetwork(WifiNetwork network)
	{
		if (_pair.HasValue) return;
		if (!network.Connected && !network.JoinsAtOnce)
		{
			NotificationCoordinator.OpenPath("ms-availablenetworks:");
			return;
		}
		_pair = new PendingPair(network.Name, network.Name, !network.Connected, _uptimeStopwatch.Elapsed.TotalSeconds + 20.3, false);
		ChangeWifiConnection(network);
		NotifyChanged();
	}

	internal void ChangeWifiConnection(WifiNetwork network)
	{
		if (network.Connected) _wifiService.Disconnect();
		else _wifiService.Connect(network);
	}

	// Both views observe the same WLAN client. A list can close or change kind
	// while the other view is open without interrupting that view's subscription.
	internal Action WatchTrayWifi(Action<WifiReading> changed, Action failed)
	{
		bool running = TrayWifiChanged != null || (_activeListKind() == ControlListKind.WiFi && WifiOn);
		TrayWifiChanged += changed;
		TrayWifiFailed += failed;
		if (!running)
		{
			_nextWifiScanAt = _uptimeStopwatch.Elapsed.TotalSeconds + WifiScanInterval;
			_wifiReading = new WifiReading(WifiAccess.Looking, []);
		}
		else if (_wifiReading.Access != WifiAccess.Looking) changed(_wifiReading);
		_wifiService.StartMonitoring();
		return () =>
		{
			TrayWifiChanged -= changed;
			TrayWifiFailed -= failed;
			if (!_disposed && TrayWifiChanged == null && (_activeListKind() != ControlListKind.WiFi || !WifiOn))
				_wifiService.StopMonitoring();
		};
	}

	internal void RefreshTrayWifi(bool force = false) => RefreshWifi(_uptimeStopwatch.Elapsed.TotalSeconds, force);

	private void RefreshWifi(double nowSeconds, bool force = false)
	{
		if (!force && nowSeconds < _nextWifiScanAt) return;
		_nextWifiScanAt = nowSeconds + WifiScanInterval;
		_wifiService.RequestScan();
	}

	internal bool CanSwitch(PairedDevice device) => BluetoothOn && device.Switchable && !_manageInWindows.Contains(device.Key);

	internal void ToggleBluetoothDevice(PairedDevice device)
	{
		if (_pair.HasValue || !CanSwitch(device)) return;
		var request = new PendingPair(device.Key, device.Name, !device.Connected, _uptimeStopwatch.Elapsed.TotalSeconds + 20.3, true);
		_pair = request;
		NotifyChanged();
		Task.Run(() =>
		{
			if (!BluetoothAudioRouter.SetDeviceConnected(device, request.Connect))
			{
				_post(() =>
				{
					if (!_disposed && _pair == request) ManageInWindows(request);
				});
			}
		});
	}

	private void ManageInWindows(PendingPair request)
	{
		_pair = null;
		_manageInWindows.Add(request.Key);
		_notifications.Show(request.Name, GlimbarLocalization.Translate("Open Bluetooth settings in Windows to manage this device."),
			null, 0f, NoticeGlyph.Warning);
		NotifyChanged();
	}

	internal void ResetControlList(double nowSeconds)
	{
		if (TrayWifiChanged == null)
		{
			_nextWifiScanAt = nowSeconds + WifiScanInterval;
			_wifiReading = new WifiReading(WifiAccess.Looking, []);
		}
	}

	internal void CloseControlList()
	{
		if (_pair is { Bluetooth: false }) _pair = null;
		if (TrayWifiChanged == null) _wifiService.StopMonitoring();
		if (TrayBluetoothChanged == null) CloseBluetoothList();
	}

	internal Action WatchTrayBluetooth(Action changed)
	{
		TrayBluetoothChanged += changed;
		SyncBluetoothList();
		return () =>
		{
			TrayBluetoothChanged -= changed;
			if (!BluetoothListOpen) CloseBluetoothList();
		};
	}

	private void CloseBluetoothList()
	{
		if (_pair is { Bluetooth: true }) _pair = null;
		_bluetoothAudioRouter?.Dispose();
		_bluetoothAudioRouter = null;
		_manageInWindows.Clear();
	}

	internal void RefreshBluetoothAudio() => _bluetoothAudioRouter?.RefreshAudioDevices();

	internal void SyncControlListWatch(ControlListKind kind)
	{
		if (kind == ControlListKind.WiFi && _wifiRadioController.IsOn) _wifiService.StartMonitoring();
		else if (TrayWifiChanged == null) _wifiService.StopMonitoring();
		if (kind == ControlListKind.Bluetooth) SyncBluetoothList();
		else if (TrayBluetoothChanged == null) CloseBluetoothList();
	}

	private void SyncBluetoothList()
	{
		if (!BluetoothOn && _pair is { Bluetooth: true }) _pair = null;
		if (_bluetoothAudioRouter != null) { RefreshBluetoothAudio(); return; }
		_pairedDevices = [];
		BluetoothSearching = true;
		BluetoothListFailed = false;
		_bluetoothAudioRouter = new BluetoothAudioRouter(OnPairedDevicesChanged);
	}

	internal bool Tick(double nowSeconds, ControlListKind kind)
	{
		if (kind == ControlListKind.WiFi && _wifiRadioController.IsOn) RefreshWifi(nowSeconds);
		if (_pair is { } pending && nowSeconds >= pending.Until)
		{
			if (pending.Bluetooth)
			{
				ManageInWindows(pending);
				return true;
			}
			_pair = null;
			_notifications.Show(pending.Name, pending.Connect
				? GlimbarLocalization.Translate("It did not connect. See that it is switched on and no more than a room away.")
				: GlimbarLocalization.Translate("It did not disconnect."), null, 0f, NoticeGlyph.Warning);
			NotifyChanged();
			return true;
		}
		return false;
	}

	private void NotifyChanged()
	{
		Changed?.Invoke();
		TrayBluetoothChanged?.Invoke();
		_display.InvalidateIsland();
	}

	private void OnWifiReadingChanged(WifiReading reading) => _post(() => ApplyWifiReading(reading));

	private void ApplyWifiReading(WifiReading reading)
	{
		bool islandOpen = _activeListKind() == ControlListKind.WiFi;
		if (!islandOpen && TrayWifiChanged == null) return;
		_wifiReading = reading;
		TrayWifiChanged?.Invoke(reading);
		if (!islandOpen) return;
		if (_pair is { Bluetooth: false } pending &&
			reading.Networks.Any(network => network.Connected && network.Name == pending.Key) == pending.Connect)
		{
			_pair = null;
		}
		NotifyChanged();
	}

	private void OnWifiConnectionFailed(string networkKey, string message) =>
		_post(() =>
		{
			TrayWifiFailed?.Invoke();
			if (_pair is { Bluetooth: false } pending && pending.Key == networkKey)
			{
				_pair = null;
				_notifications.Show(networkKey, message.Length > 0 ? message : GlimbarLocalization.Translate("It did not connect."), null, 0f, NoticeGlyph.Warning);
				NotifyChanged();
			}
		});

	private void OnPairedDevicesChanged(BluetoothAudioRouter source, IReadOnlyList<PairedDevice> devices, bool failed) =>
		_post(() =>
		{
			if (_disposed || source != _bluetoothAudioRouter || !BluetoothListOpen) return;
			if (!BluetoothSearching && BluetoothListFailed == failed && _pairedDevices.SequenceEqual(devices)) return;
			_pairedDevices = devices;
			BluetoothSearching = false;
			BluetoothListFailed = failed;
			if (_pair is { Bluetooth: true } pending)
			{
				PairedDevice matching = devices.FirstOrDefault(device => device.Key == pending.Key);
				if (matching.Id == null || matching.Connected == pending.Connect) _pair = null;
			}
			NotifyChanged();
		});

	// Publish initial battery readings without replaying connection HUDs on wake.
	private void OnBluetoothDevicesEnumerated() => _post(() =>
	{
		if (!_disposed && BluetoothListOpen) NotifyChanged();
	});

	private void OnBluetoothDeviceChanged(BluetoothEvent bluetoothEvent, BluetoothDeviceInfo device) =>
		_post(() =>
		{
			if (_disposed) return;
			if (BluetoothListOpen) NotifyChanged();
			if (bluetoothEvent != BluetoothEvent.BatteryChanged)
			{
				bool canNotify = _notificationRateLimiter.TryAcquire(device.Id, Environment.TickCount64 / 1000.0);
				if (_notificationRateLimiter.RateLimited)
				{
					AppLogger.Log($"Bluetooth: {device.Name} keeps connecting and disconnecting; its notices are left out until it has been still for {15.0:0} minutes");
				}
				if (canNotify && _settingsStore.Current.ShowBluetoothHud)
				{
					_connectedBluetoothDevice = device;
					_hud.Show(bluetoothEvent == BluetoothEvent.Connected ? HudKind.DeviceConnected : HudKind.DeviceDisconnected,
						_batteryHudSeconds, "");
				}
			}
			EvaluatePeripheralBatteryAlerts();
		});

	private void OnControllerBatteryChanged() =>
		_post(() =>
		{
			InvalidateIsland();
			EvaluatePeripheralBatteryAlerts();
		});

	private void EvaluatePeripheralBatteryAlerts()
	{
		if (!_settingsStore.Current.ShowPeripheralLowBatteryHud) return;
		foreach (BluetoothDeviceInfo device in GetBatteryDevices())
		{
			if (device.Stale || !device.BatteryPercent.HasValue) continue;
			if (!_batteryAlerts.Observe(device.Id, device.BatteryPercent, device.Charging)) continue;
			_hud.Show(HudKind.PeripheralLowBattery, _batteryHudSeconds * 1.5f, $"{device.Name} · {device.BatteryPercent}%");
		}
	}

	private void OnUsbVolumeChanged(string text) =>
		_post(() =>
		{
			if (_settingsStore.Current.ShowUsbHud)
			{
				_hud.Show(HudKind.UsbDevice, _batteryHudSeconds, text);
			}
		});

	private void OnRadioStateChanged() => _post(InvalidateIsland);

	private void OnBluetoothRadioStateChanged() => _post(() =>
	{
		if (_disposed) return;
		if (!BluetoothListOpen)
		{
			InvalidateIsland();
			return;
		}
		SyncBluetoothList();
		NotifyChanged();
	});

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		if (_started)
		{
			_wifiService.ReadingChanged -= OnWifiReadingChanged;
			_wifiService.ConnectionFailed -= OnWifiConnectionFailed;
			_bluetoothDeviceService.DeviceChanged -= OnBluetoothDeviceChanged;
			_bluetoothDeviceService.DevicesEnumerated -= OnBluetoothDevicesEnumerated;
			_controllerBatteryService.DevicesChanged -= OnControllerBatteryChanged;
			_bluetoothRadioController.RadioStateChanged -= OnBluetoothRadioStateChanged;
			_wifiRadioController.RadioStateChanged -= OnRadioStateChanged;
		}
		_bluetoothRadioController.Dispose();
		_wifiRadioController.Dispose();
		if (_usbWatcher is { } usbWatcher)
		{
			_usbWatcher = null;
			usbWatcher.VolumeChanged -= OnUsbVolumeChanged;
			usbWatcher.Dispose();
		}
		_wifiService.Dispose();
		CloseBluetoothList();
		_bluetoothDeviceService.Dispose();
		_controllerBatteryService.Dispose();
	}
}
