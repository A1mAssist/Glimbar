using System.Collections.Generic;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	internal sealed class BatteryDeviceList
	{
		private IReadOnlyList<BluetoothDeviceInfo>? _bluetooth, _controllers;
		private IReadOnlyList<BluetoothDeviceInfo> _items = [];

		internal IReadOnlyList<BluetoothDeviceInfo> Resolve(IReadOnlyList<BluetoothDeviceInfo> bluetooth,
			IReadOnlyList<BluetoothDeviceInfo> controllers)
		{
			if (controllers.Count == 0) return bluetooth;
			if (ReferenceEquals(bluetooth, _bluetooth) && ReferenceEquals(controllers, _controllers))
				return _items;

			var items = new List<BluetoothDeviceInfo>(bluetooth.Count + controllers.Count);
			items.AddRange(bluetooth);
			items.AddRange(controllers);
			_bluetooth = bluetooth;
			_controllers = controllers;
			return _items = items.AsReadOnly();
		}
	}
}
