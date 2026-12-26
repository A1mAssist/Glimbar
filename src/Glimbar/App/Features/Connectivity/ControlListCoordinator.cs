using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Connectivity;

internal sealed class ControlListCoordinator : IDisposable
{
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly IslandPanelState _panelState;
	private readonly Action _invalidateIsland;
	private readonly AudioCoordinator _audio;
	private readonly Stopwatch _uptimeStopwatch;
	private ControlListKind _kind;
	private IReadOnlyList<(ControlListRow Row, Action? Click)> _rows = [];
	private IReadOnlyList<ControlListRow> _displayRows = [];
	private string _message = "";
	private float _scroll;
	private double _openedAt;
	private bool _wifiScanTakingLong;
	private bool _radioOn;

	internal ControlListCoordinator(
		DeviceConnectivityCoordinator connectivity,
		PowerCoordinator power,
		QuickSettingsCoordinator quickSettings,
		IslandPanelState panelState,
		Action invalidateIsland,
		AudioCoordinator audio,
		Stopwatch uptimeStopwatch)
	{
		_connectivity = connectivity;
		_power = power;
		_quickSettings = quickSettings;
		_panelState = panelState;
		_invalidateIsland = invalidateIsland;
		_audio = audio;
		_uptimeStopwatch = uptimeStopwatch;
		_connectivity.Changed += OnConnectivityChanged;
		_power.Changed += OnPowerChanged;
	}

	internal ControlListKind Kind => _kind;
	internal IReadOnlyList<ControlListRow> DisplayRows => _displayRows;
	internal string Message => _message;
	internal float Scroll => _scroll;

	internal bool IsControlListHit(Hit hit) => MapIslandHitToControlListKind(hit.Kind) != ControlListKind.None;

	internal ControlListKind MapIslandHitToControlListKind(IslandHit hit)
	{
		switch (hit)
		{
			case IslandHit.WiFiToggle:
				return ControlListKind.WiFi;
			case IslandHit.BluetoothToggle:
				return ControlListKind.Bluetooth;
			case IslandHit.MuteToggle when _audio.AppVolumeEnabled:
				return ControlListKind.AppMixer;
			case IslandHit.NightLightToggle:
				if (_quickSettings.NightLightStrength.HasValue && _kind != ControlListKind.NightLight)
					return ControlListKind.NightLight;
				break;
		}
		return ControlListKind.None;
	}

	internal bool HandleControlsPanelHit(IslandWindow window)
	{
		if (window.PanelController.Mode != IslandMode.Expanded ||
			window.PanelController.CurrentPanel != CardPanel.Controls)
			return false;
		Hit hit = window.GetPointerHit();
		ControlListKind kind = hit.Kind == IslandHit.ControlMore
			? (ControlListKind)hit.Index
			: MapIslandHitToControlListKind(hit.Kind);
		if (kind == ControlListKind.None) return false;
		Open(kind);
		return true;
	}

	internal void Open(ControlListKind kind)
	{
		if (kind == ControlListKind.AppMixer && !_audio.AppVolumeEnabled) return;
		Close();
		_audio.CloseDevicePicker();
		_kind = kind;
		_openedAt = _uptimeStopwatch.Elapsed.TotalSeconds;
		_wifiScanTakingLong = false;
		_connectivity.ResetControlList(_openedAt);
		if (kind == ControlListKind.PowerPlans) _power.RefreshPowerPlans();
		_connectivity.SyncControlListWatch(kind);
		RebuildRows();
		_invalidateIsland();
	}

	internal void Close()
	{
		_kind = ControlListKind.None;
		_rows = [];
		_displayRows = [];
		_message = "";
		_scroll = 0f;
		_connectivity.CloseControlList();
		_invalidateIsland();
	}

	internal void CloseIfOpen()
	{
		if (_kind != ControlListKind.None) Close();
	}

	internal void Tick(double nowSeconds, bool active)
	{
		_power.Tick(nowSeconds, active);
		if (_kind != ControlListKind.None && !_panelState.IsVisible(CardPanel.Controls))
		{
			Close();
		}
		if (_connectivity.Tick(nowSeconds, _kind)) return;
		if (_kind is ControlListKind.None or ControlListKind.NightLight or ControlListKind.AppMixer) return;
		bool scanTakingLong = _kind == ControlListKind.WiFi &&
			_connectivity.WifiReading.Access == WifiAccess.Looking &&
			nowSeconds - _openedAt >= 1.5;
		if (scanTakingLong != _wifiScanTakingLong)
		{
			_wifiScanTakingLong = scanTakingLong;
			RebuildRows();
		}
		bool? radioState = GetRadioState();
		if (radioState.HasValue)
		{
			bool radioOn = radioState == true;
			if (radioOn != _radioOn)
			{
				_connectivity.SyncControlListWatch(_kind);
				RebuildRows();
			}
		}
	}

	internal void ActivateRow(int index)
	{
		if (index >= 0 && index < _rows.Count) _rows[index].Click?.Invoke();
	}

	internal void OpenSettings()
	{
		NotificationCoordinator.OpenPath(_kind switch
		{
			ControlListKind.WiFi => "ms-settings:network-wifi",
			ControlListKind.Bluetooth => "ms-settings:bluetooth",
			ControlListKind.NightLight => "ms-settings:nightlight",
			ControlListKind.AppMixer => "ms-settings:apps-volume",
			_ => "powercfg.cpl",
		});
	}

	internal bool ScrollBy(IslandWindow window, int delta)
	{
		if (_kind == ControlListKind.None || window.PanelController.CurrentPanel != CardPanel.Controls)
			return false;
		var (contentHeight, viewportHeight) = window.Renderer.ControlListScrollMetrics;
		_scroll = global::Glimbar.Core.Media.Lyrics.ScrollGeometry.ScrollByWheel(_scroll, delta, 84f, contentHeight, viewportHeight);
		_invalidateIsland();
		return true;
	}

	internal void SmoothScroll(IslandWindow window, float offset)
	{
		var (contentHeight, viewportHeight) = window.Renderer.ControlListScrollMetrics;
		_scroll = global::Glimbar.Core.Media.Lyrics.ScrollGeometry.ClampOffset(_scroll - offset, contentHeight, viewportHeight);
		_invalidateIsland();
	}

	internal void ActivatePowerPlanChip(int index)
	{
		PowerPlanRow? row = _power.SelectedPlanRow;
		if (row is null) return;
		if (index >= 0 && index < row.Named.Count) _power.ApplyPowerPlan(row.Named[index]);
		else Open(ControlListKind.PowerPlans);
	}

	private void OnConnectivityChanged()
	{
		if (_kind is ControlListKind.WiFi or ControlListKind.Bluetooth)
			RebuildRows();
	}

	internal void RefreshAppMixer()
	{
		if (_kind != ControlListKind.AppMixer) return;
		if (_audio.AppVolumeEnabled) RebuildRows();
		else Close();
	}

	private void OnPowerChanged()
	{
		if (_kind == ControlListKind.PowerPlans)
			RebuildRows();
	}

	private bool? GetRadioState() =>
		_kind switch
		{
			ControlListKind.WiFi => _connectivity.WifiOn,
			ControlListKind.Bluetooth => _connectivity.BluetoothOn,
			_ => null,
		};

	private void RebuildRows()
	{
		var list = new List<(ControlListRow Row, Action? Click)>();
		_message = "";
		_radioOn = GetRadioState() == true;
		switch (_kind)
		{
			case ControlListKind.WiFi:
				BuildWifiRows(list);
				break;
			case ControlListKind.AppMixer:
				foreach (var app in _audio.AppVolumes)
					list.Add((new ControlListRow(app.Name) { Audio = app }, null));
				if (list.Count == 0) _message = GlimbarLocalization.Translate("No apps are playing audio.");
				break;
			case ControlListKind.Bluetooth:
				_message = BuildBluetoothRows(_connectivity, list, OpenSettings);
				break;
			case ControlListKind.PowerPlans:
				foreach (PowerPlan plan in _power.Plans)
				{
					list.Add((new ControlListRow(plan.Name, "", plan.Id == _power.ActivePlanId, false, false, 0,
						BatteryDevice.Bluetooth, ""), () => _power.ApplyPowerPlan(plan)));
				}
				break;
		}
		_displayRows = list.ConvertAll(static entry => entry.Row).AsReadOnly();
		_rows = list;
		_invalidateIsland();
	}

	private void BuildWifiRows(List<(ControlListRow Row, Action? Click)> rows)
	{
		if (!_connectivity.WifiOn)
		{
			rows.Add((new ControlListRow(GlimbarLocalization.Translate("Turn on Wi-Fi"), "", false, false, false, 0,
				BatteryDevice.Bluetooth, ""), _connectivity.ToggleWifiPower));
			return;
		}
		WifiReading reading = _connectivity.WifiReading;
		switch (reading.Access)
		{
			case WifiAccess.Looking:
				_message = _wifiScanTakingLong
					? GlimbarLocalization.Translate("Windows may be asking to use your location: a list of networks shows where you are, so it wants your yes first.")
					: GlimbarLocalization.Translate("Looking for networks…");
				break;
			case WifiAccess.Denied:
				_message = GlimbarLocalization.Translate("Windows lists networks only for apps that may use your location.");
				rows.Add((new ControlListRow(GlimbarLocalization.Translate("Location settings"), "", false, false, false, 3,
					BatteryDevice.Bluetooth, ""), () => NotificationCoordinator.OpenPath("ms-settings:privacy-location")));
				rows.Add((new ControlListRow(GlimbarLocalization.Translate("Windows' own list"), "", false, false, false, 3,
					BatteryDevice.Bluetooth, ""), () => NotificationCoordinator.OpenPath("ms-availablenetworks:")));
				break;
			default:
				_message = GlimbarLocalization.Translate("Windows has no networks to show.");
				break;
			case WifiAccess.Ready:
				if (reading.Networks.Count == 0)
				{
					_message = GlimbarLocalization.Translate("No networks in range.");
					break;
				}
				foreach (WifiNetwork network in reading.Networks)
				{
					bool? connecting = _connectivity.PendingConnect(network.Name);
					bool isSwitching = connecting.HasValue;
					string statusText = isSwitching
						? (connecting == true ? GlimbarLocalization.Translate("Connecting…") : GlimbarLocalization.Translate("Disconnecting…"))
						: network.Connected ? GlimbarLocalization.Translate("Connected")
						: network.Saved ? GlimbarLocalization.Translate("Saved") : "";
					string actionLabel = network.Connected
						? GlimbarLocalization.Translate("Disconnect")
						: network.JoinsAtOnce ? GlimbarLocalization.Translate("Connect") : GlimbarLocalization.Translate("Enter password");
					rows.Add((new ControlListRow(network.Name, statusText, network.Connected, isSwitching,
						!network.JoinsAtOnce && !network.Connected, WifiNetworkRanking.GetSignalBars(network.Signal),
						BatteryDevice.Bluetooth, actionLabel), () => _connectivity.ToggleWifiNetwork(network)));
				}
				break;
		}
	}

	internal void RefreshBluetoothAudio() => _connectivity.RefreshBluetoothAudio();

	internal static string BuildBluetoothRows(DeviceConnectivityCoordinator devices, List<(ControlListRow Row, Action? Click)> rows, Action openSettings)
	{
		string message = "";
		bool on = devices.BluetoothOn;
		if (!on)
		{
			string action = devices.CanToggleBluetooth ? "Turn on Bluetooth" : "Manage in Windows";
			rows.Add((new ControlListRow(GlimbarLocalization.Translate(action)), devices.ToggleBluetoothPower));
		}
		IReadOnlyList<PairedDevice> pairedDevices = devices.PairedDevices;
		if (devices.BluetoothListFailed)
			message = GlimbarLocalization.Translate("Windows couldn't list paired devices. Check Bluetooth settings.");
		else if (on && pairedDevices.Count == 0)
			message = devices.BluetoothSearching
				? GlimbarLocalization.Translate("Looking for devices…")
				: GlimbarLocalization.Translate("Nothing is paired with this PC yet. Add a device in Windows settings.");
		var source = devices.ConnectedBluetoothDevices;
		foreach (PairedDevice device in pairedDevices)
		{
			var row = BluetoothRow(device with { Connected = on && device.Connected, Switchable = devices.CanSwitch(device) },
				source, devices.PendingConnect(device.Key, bluetooth: true), devices.BluetoothBusy);
			rows.Add((row, row.Busy ? null : row.OpensSettings ? openSettings : () => devices.ToggleBluetoothDevice(device)));
		}
		return message;
	}

	internal static ControlListRow BluetoothRow(PairedDevice device, IReadOnlyList<BluetoothDeviceInfo> connected, bool? pending, bool busy)
	{
		var reading = connected.FirstOrDefault(item => !item.Stale && item.BatteryPercent is >= 0 and <= 100 &&
			(item.Id == device.Id || device.Container != Guid.Empty && item.Container == device.Container));
		string status = pending switch
		{
			true => GlimbarLocalization.Translate("Connecting…"),
			false => GlimbarLocalization.Translate("Disconnecting…"),
			_ when !device.Connected => GlimbarLocalization.Translate("Not connected"),
			_ when reading.BatteryPercent is int level => GlimbarLocalization.TranslateFormat("Connected · {0}%", level),
			_ => GlimbarLocalization.Translate("Connected")
		};
		string action = !device.Switchable ? "Manage in Windows" : device.Connected ? "Disconnect" : "Connect";
		return new ControlListRow(device.Name, status, device.Connected, pending.HasValue || device.Switchable && busy,
			Device: device.Kind, Hover: GlimbarLocalization.Translate(action)) { OpensSettings = !device.Switchable };
	}

	public void Dispose()
	{
		_connectivity.Changed -= OnConnectivityChanged;
		_power.Changed -= OnPowerChanged;
	}
}
