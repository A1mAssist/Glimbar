using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Core.Devices;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void ApplyPairedDevices(IReadOnlyList<PairedDevice> devices, bool searching)
	{
		if (_controlListKind != ControlListKind.Bluetooth)
		{
			return;
		}
		_pairedDevices = devices;
		_bluetoothSearching = searching;
		(string, string, bool, double)? pair = _pair;
		if (pair.HasValue)
		{
			(string Key, string Name, bool Connect, double Until) pendingChange = pair.GetValueOrDefault();
			PairedDevice matchingDevice = devices.FirstOrDefault((PairedDevice candidate) => candidate.Id == pendingChange.Key);
			if (matchingDevice.Id != null && matchingDevice.Connected == pendingChange.Connect)
			{
				_pair = null;
			}
		}
		RebuildControlListRows();
	}

	private void ToggleBluetoothDevice(PairedDevice device)
	{
		(string, string, bool, double)? pair = _pair;
		if (pair.HasValue || !device.Switchable)
		{
			return;
		}
		bool shouldConnect = !device.Connected;
		_pair = (device.Id, device.Name, shouldConnect, _uptimeStopwatch.Elapsed.TotalSeconds + 20.3);
		RebuildControlListRows();
		Task.Run(() =>
		{
			if (!BluetoothAudioRouter.SetDeviceConnected(device, shouldConnect))
			{
				PostToMainThread(() =>
				{
					if (!(_pair?.Key != device.Id))
					{
						_pair = null;
						ShowNotification(device.Name, GlimbarLocalization.Translate("Windows would not do that for this device."), null, 0f, NoticeGlyph.Warning);
						RebuildControlListRows();
					}
				});
			}
		});
	}

	private void BuildBluetoothRows(List<(ControlListRow, Action?)> rows)
	{
		if (!_bluetoothRadioController.IsOn)
		{
			rows.Add((new ControlListRow(GlimbarLocalization.Translate("Turn on Bluetooth"), "", false, false, false, 0, BatteryDevice.Bluetooth, ""), _bluetoothRadioController.TogglePower));
			return;
		}
		if (_pairedDevices.Count == 0)
		{
			_controlListMessage = (_bluetoothSearching ? GlimbarLocalization.Translate("Nothing is paired with this PC yet. Add a device in Windows settings.") : GlimbarLocalization.Translate("Looking for devices…"));
			return;
		}
		IReadOnlyList<BluetoothDeviceInfo> source = _bluetoothDeviceService.GetConnectedDevices();
		foreach (PairedDevice device in _pairedDevices)
		{
			bool? connecting = _pair is { } pending && pending.Key == device.Id ? pending.Connect : null;
			bool isSwitching = connecting.HasValue;
			int? batteryPercent = (device.Connected ? source.FirstOrDefault((BluetoothDeviceInfo bluetoothDevice) => bluetoothDevice.Name == device.Name && bluetoothDevice.BatteryPercent.HasValue).BatteryPercent : ((int?)null));
			string statusText;
			if (!isSwitching)
			{
				if (device.Connected)
				{
					if (batteryPercent.HasValue)
					{
						int valueOrDefault = batteryPercent.GetValueOrDefault();
						statusText = $"{valueOrDefault}%";
					}
					else
					{
						statusText = GlimbarLocalization.Translate("Connected");
					}
				}
				else
				{
					statusText = GlimbarLocalization.Translate("Not connected");
				}
			}
			else
			{
				statusText = (connecting == true ? GlimbarLocalization.Translate("Connecting…") : GlimbarLocalization.Translate("Disconnecting…"));
			}
			string actionLabel;
			if (device.Switchable)
			{
				actionLabel = (device.Connected ? GlimbarLocalization.Translate("Disconnect") : GlimbarLocalization.Translate("Connect"));
			}
			else
			{
				actionLabel = (device.Connected ? "" : GlimbarLocalization.Translate("Turn it on to connect"));
			}
			rows.Add((new ControlListRow(device.Name, statusText, device.Connected, isSwitching, false, 0, device.Kind, actionLabel), device.Switchable ? ((Action)(() =>
			{
				ToggleBluetoothDevice(device);
			})) : null));
		}
	}
}
