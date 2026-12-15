using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Core.Devices;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void ApplyWifiReading(WifiReading reading)
	{
		if (_controlListKind != ControlListKind.WiFi)
		{
			return;
		}
		_wifiReading = reading;
		(string, string, bool, double)? pair = _pair;
		if (pair.HasValue)
		{
			(string Key, string Name, bool Connect, double Until) pendingChange = pair.GetValueOrDefault();
			if (reading.Networks.Any((WifiNetwork network) => network.Connected && network.Name == pendingChange.Key) == pendingChange.Connect)
			{
				_pair = null;
			}
		}
		RebuildControlListRows();
	}

	private void HandleWifiConnectFailed(string networkKey, string message)
	{
		if (!(_pair?.Key != networkKey))
		{
			_pair = null;
			ShowNotification(networkKey, (message.Length > 0) ? message : GlimbarLocalization.Translate("It did not connect."), null, 0f, NoticeGlyph.Warning);
			RebuildControlListRows();
		}
	}

	private void ToggleWifiNetwork(WifiNetwork network)
	{
		(string, string, bool, double)? pair = _pair;
		if (pair.HasValue)
		{
			return;
		}
		if (!network.Connected && !network.JoinsAtOnce)
		{
			OpenPath("ms-availablenetworks:");
			return;
		}
		_pair = (network.Name, network.Name, !network.Connected, _uptimeStopwatch.Elapsed.TotalSeconds + 20.3);
		if (network.Connected)
		{
			_wifiService.Disconnect();
		}
		else
		{
			_wifiService.Connect(network);
		}
		RebuildControlListRows();
	}

	private void BuildWifiRows(List<(ControlListRow, Action?)> rows)
	{
		if (!_wifiRadioController.IsOn)
		{
			rows.Add((new ControlListRow(GlimbarLocalization.Translate("Turn on Wi-Fi"), "", false, false, false, 0, BatteryDevice.Bluetooth, ""), _wifiRadioController.TogglePower));
			return;
		}
		switch (_wifiReading.Access)
		{
			case WifiAccess.Looking:
				_controlListMessage = (_wifiScanTakingLong ? GlimbarLocalization.Translate("Windows may be asking to use your location: a list of networks shows where you are, so it wants your yes first.") : GlimbarLocalization.Translate("Looking for networks…"));
				break;
			case WifiAccess.Denied:
				_controlListMessage = GlimbarLocalization.Translate("Windows lists networks only for apps that may use your location.");
				rows.Add((new ControlListRow(GlimbarLocalization.Translate("Location settings"), "", false, false, false, 3, BatteryDevice.Bluetooth, ""), () =>
				{
					OpenPath("ms-settings:privacy-location");
				}
				));
				rows.Add((new ControlListRow(GlimbarLocalization.Translate("Windows' own list"), "", false, false, false, 3, BatteryDevice.Bluetooth, ""), () =>
				{
					OpenPath("ms-availablenetworks:");
				}
				));
				break;
			default:
				_controlListMessage = GlimbarLocalization.Translate("Windows has no networks to show.");
				break;
			case WifiAccess.Ready:
				if (_wifiReading.Networks.Count == 0)
				{
					_controlListMessage = GlimbarLocalization.Translate("No networks in range.");
					break;
				}
				{
					foreach (WifiNetwork network in _wifiReading.Networks)
					{
						bool? connecting = _pair is { } pending && pending.Key == network.Name ? pending.Connect : null;
						bool isSwitching = connecting.HasValue;
						string statusText;
						if (isSwitching)
						{
							statusText = (connecting == true ? GlimbarLocalization.Translate("Connecting…") : GlimbarLocalization.Translate("Disconnecting…"));
						}
						else if (network.Connected)
						{
							statusText = GlimbarLocalization.Translate("Connected");
						}
						else
						{
							statusText = (network.Saved ? GlimbarLocalization.Translate("Saved") : "");
						}
						string actionLabel;
						if (network.Connected)
						{
							actionLabel = GlimbarLocalization.Translate("Disconnect");
						}
						else
						{
							actionLabel = (network.JoinsAtOnce ? GlimbarLocalization.Translate("Connect") : GlimbarLocalization.Translate("Enter password"));
						}
						rows.Add((new ControlListRow(network.Name, statusText, network.Connected, isSwitching, !network.JoinsAtOnce && !network.Connected, WifiNetworkRanking.GetSignalBars(network.Signal), BatteryDevice.Bluetooth, actionLabel), () =>
						{
							ToggleWifiNetwork(network);
						}
						));
					}
					break;
				}
		}
	}
}
