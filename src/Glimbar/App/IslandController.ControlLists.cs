using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Core.Devices;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Platform.Graphics;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void SubscribeControlServices()
	{
		_wifiService.ReadingChanged += (WifiReading wifiReading) =>
		{
			PostToMainThread(() =>
			{
				ApplyWifiReading(wifiReading);
			});
		};
		_wifiService.ConnectionFailed += (string networkKey, string message) =>
		{
			PostToMainThread(() =>
			{
				HandleWifiConnectFailed(networkKey, message);
			});
		};
		_bluetoothAudioRouter.DevicesChanged += (IReadOnlyList<PairedDevice> devices, bool searching) =>
		{
			PostToMainThread(() =>
			{
				ApplyPairedDevices(devices, searching);
			});
		};
	}

	private bool IsControlListHit(Hit hit)
	{
		return MapIslandHitToControlListKind(hit.Kind) != ControlListKind.None;
	}

	private ControlListKind MapIslandHitToControlListKind(IslandHit hit)
	{
		switch (hit)
		{
			case IslandHit.WiFiToggle:
				return ControlListKind.WiFi;
			case IslandHit.BluetoothToggle:
				return ControlListKind.Bluetooth;
			case IslandHit.NightLightToggle:
				{
					int? number = _nightLightStrength;
					if (number.HasValue && _controlListKind != ControlListKind.NightLight)
					{
						return ControlListKind.NightLight;
					}
					break;
				}
		}
		return ControlListKind.None;
	}

	private bool HandleControlsPanelHit(IslandWindow window)
	{
		if (window.PanelController.Mode != IslandMode.Expanded || window.PanelController.CurrentPanel != CardPanel.Controls)
		{
			return false;
		}
		Hit hit = window.GetPointerHit();
		ControlListKind controlListKind = ((hit.Kind == IslandHit.ControlMore) ? ((ControlListKind)hit.Index) : MapIslandHitToControlListKind(hit.Kind));
		if (controlListKind == ControlListKind.None)
		{
			return false;
		}
		OpenControlList(controlListKind);
		return true;
	}

	private void OpenControlList(ControlListKind kind)
	{
		CloseControlList();
		_devicePickerState = DevicePickerState.Empty;
		_controlListKind = kind;
		_controlListOpenedAt = _uptimeStopwatch.Elapsed.TotalSeconds;
		_nextWifiScanAt = _controlListOpenedAt + 12.07;
		_wifiScanTakingLong = false;
		_wifiReading = new WifiReading(WifiAccess.Looking, Array.Empty<WifiNetwork>());
		_pairedDevices = Array.Empty<PairedDevice>();
		_bluetoothSearching = false;
		if (kind == ControlListKind.PowerPlans)
		{
			RefreshPowerPlans();
		}
		SyncControlListWatchers();
		RebuildControlListRows();
		InvalidateIsland();
	}

	private void CloseControlList()
	{
		_controlListKind = ControlListKind.None;
		_controlListRows = [];
		_controlDisplayRows = [];
		_controlListMessage = "";
		_controlListScroll = 0f;
		_pair = null;
		_wifiService.StopMonitoring();
		_bluetoothAudioRouter.StopWatching();
		InvalidateIsland();
	}

	private void SyncControlListWatchers()
	{
		if (_controlListKind == ControlListKind.WiFi && _wifiRadioController.IsOn)
		{
			_wifiService.StartMonitoring();
		}
		else
		{
			_wifiService.StopMonitoring();
		}
		if (_controlListKind == ControlListKind.Bluetooth && _bluetoothRadioController.IsOn)
		{
			_bluetoothAudioRouter.StartWatching();
		}
		else
		{
			_bluetoothAudioRouter.StopWatching();
		}
	}

	private void TickControlList(double nowSeconds, bool active)
	{
		if (active && nowSeconds >= _nextPowerPlanRefreshAt)
		{
			_nextPowerPlanRefreshAt = nowSeconds + 1.0;
			RefreshPowerPlans();
		}
		if (_controlListKind == ControlListKind.None)
		{
			return;
		}
		if (!IsCardPanelVisible(CardPanel.Controls))
		{
			CloseControlList();
		}
		else
		{
			if (_controlListKind == ControlListKind.NightLight)
			{
				return;
			}
			if (_controlListKind == ControlListKind.WiFi && _wifiRadioController.IsOn && nowSeconds >= _nextWifiScanAt)
			{
				_nextWifiScanAt = nowSeconds + 12.07;
				_wifiService.RequestScan();
			}
			(string, string, bool, double)? pair = _pair;
			if (pair.HasValue)
			{
				(string, string, bool, double) valueOrDefault = pair.GetValueOrDefault();
				if (nowSeconds >= valueOrDefault.Item4)
				{
					_pair = null;
					ShowNotification(valueOrDefault.Item2, valueOrDefault.Item3 ? GlimbarLocalization.Translate("It did not connect. See that it is switched on and no more than a room away.") : GlimbarLocalization.Translate("It did not disconnect."), null, 0f, NoticeGlyph.Warning);
					RebuildControlListRows();
					return;
				}
			}
			bool scanTakingLong = _controlListKind == ControlListKind.WiFi && _wifiReading.Access == WifiAccess.Looking && nowSeconds - _controlListOpenedAt >= 1.5;
			if (scanTakingLong != _wifiScanTakingLong)
			{
				_wifiScanTakingLong = scanTakingLong;
				RebuildControlListRows();
			}
			bool? radioState = GetControlListRadioState();
			if (radioState.HasValue)
			{
				bool radioOn = radioState == true;
				if (radioOn != _controlListRadioOn)
				{
					SyncControlListWatchers();
					RebuildControlListRows();
				}
			}
		}
	}

	private bool? GetControlListRadioState()
	{
		return _controlListKind switch
		{
			ControlListKind.WiFi => (bool?)_wifiRadioController.IsOn,
			ControlListKind.Bluetooth => _bluetoothRadioController.IsOn,
			_ => null,
		};
	}

	private IReadOnlyList<ControlListRow> _controlDisplayRows = [];

	private void RebuildControlListRows()
	{
		var list = new List<(ControlListRow Row, Action? Click)>();
		_controlListMessage = "";
		_controlListRadioOn = GetControlListRadioState() == true;
		switch (_controlListKind)
		{
			case ControlListKind.WiFi:
				BuildWifiRows(list);
				break;
			case ControlListKind.Bluetooth:
				BuildBluetoothRows(list);
				break;
			case ControlListKind.PowerPlans:
				foreach (PowerPlan plan in _powerPlans)
				{
					list.Add((new ControlListRow(plan.Name, "", plan.Id == _activePowerPlanGuid, false, false, 0, BatteryDevice.Bluetooth, ""), () =>
					{
						ApplyPowerPlan(plan);
					}
					));
				}
				break;
		}
		_controlDisplayRows = list.ConvertAll(static entry => entry.Row).AsReadOnly();
		_controlListRows = list;
		InvalidateIsland();
	}

	private ControlListState GetControlListState()
	{
		if (_controlListKind == ControlListKind.None)
		{
			return ControlListState.Empty;
		}
		ControlListKind controlListKind = _controlListKind;
		string text = _controlListKind switch
		{
			ControlListKind.WiFi => GlimbarLocalization.Translate("Wi-Fi"),
			ControlListKind.Bluetooth => GlimbarLocalization.Translate("Bluetooth"),
			ControlListKind.NightLight => GlimbarLocalization.Translate("Night light"),
			_ => GlimbarLocalization.Translate("Power plan"),
		};
		return new ControlListState(controlListKind, text, _controlDisplayRows, _controlListMessage,
			GlimbarLocalization.Translate("Windows settings"), _controlListScroll);
	}

	private void OpenControlSettings()
	{
		OpenPath(_controlListKind switch
		{
			ControlListKind.WiFi => "ms-settings:network-wifi",
			ControlListKind.Bluetooth => "ms-settings:bluetooth",
			ControlListKind.NightLight => "ms-settings:nightlight",
			_ => "powercfg.cpl",
		});
	}

	private void ActivateControlRow(int index)
	{
		if (index >= 0 && index < _controlListRows.Count)
		{
			_controlListRows[index].Click?.Invoke();
		}
	}

	private bool ScrollControlList(IslandWindow window, int delta)
	{
		if (_controlListKind == ControlListKind.None || window.PanelController.CurrentPanel != CardPanel.Controls)
		{
			return false;
		}
		var (contentHeight, viewportHeight) = window.Renderer.ControlListScrollMetrics;
		_controlListScroll = global::Glimbar.Core.Media.Lyrics.ScrollGeometry.ScrollByWheel(_controlListScroll, delta, 84f, contentHeight, viewportHeight);
		InvalidateIsland();
		return true;
	}

	private void SmoothScrollControlList(IslandWindow window, float offset)
	{
		var (contentHeight, viewportHeight) = window.Renderer.ControlListScrollMetrics;
		_controlListScroll = global::Glimbar.Core.Media.Lyrics.ScrollGeometry.ClampOffset(_controlListScroll - offset, contentHeight, viewportHeight);
		InvalidateIsland();
	}

	private void SetNightLightStrength(float strength)
	{
		int strengthPercent = (int)MathF.Round(Math.Clamp(strength, 0f, 1f) * 100f);
		if (strengthPercent != _nightLightStrength || !_nightLightEnabled)
		{
			NightLightService.SetStrength(strengthPercent);
			_nightLightStrength = strengthPercent;
			_nightLightEnabled = true;
			InvalidateIsland();
		}
	}
}
