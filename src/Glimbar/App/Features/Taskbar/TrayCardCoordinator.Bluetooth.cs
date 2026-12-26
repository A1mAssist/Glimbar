using System;
using System.Collections.Generic;
using System.Windows;
using Glimbar.App.Features.Connectivity;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	internal void BuildBluetooth(DeviceConnectivityCoordinator devices)
	{
		void Open() => Settings("ms-settings:bluetooth");
		var toggle = BluetoothControls(devices.ToggleBluetoothPower, Open);
		void Update()
		{
			toggle.SetChecked(devices.BluetoothOn, false);
			toggle.IsEnabled = devices.CanToggleBluetooth;
			var rows = new List<(ControlListRow, Action?)>();
			var message = ControlListCoordinator.BuildBluetoothRows(devices, rows, Open);
			ShowBluetoothRows(rows, message);
		}
		Released += devices.WatchTrayBluetooth(Update);
		Update();
	}

	internal ToggleSwitch BluetoothControls(Action toggle, Action settings)
	{
		var button = RadioHeading(GlimbarIcon.Bluetooth, L("蓝牙", "Bluetooth"), toggle);
		Body.Children.Add(Separator());
		var title = Label(L("我的设备", "My devices"), 12);
		title.Margin = new Thickness(9, 3, 0, 5);
		Body.Children.Add(title);
		Body.Children.Add(Scroll);
		Body.Children.Add(Separator());
		Footer(GlimbarIcon.Settings, L("蓝牙设置", "Bluetooth settings"), settings);
		return button;
	}

	internal void ShowBluetoothRows(IReadOnlyList<(ControlListRow Row, Action? Click)> rows, string message)
	{
		List.Children.Clear();
		if (message.Length > 0) List.Children.Add(Label(message));
		foreach (var (row, click) in rows)
			Choice(BatteryWidgetPainter.GetBatteryDeviceIcon(row.Device), row.Title, row.Active, click, row.Hover, row.Detail);
	}
}
