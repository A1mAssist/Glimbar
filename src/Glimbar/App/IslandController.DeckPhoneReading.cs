using System;
using System.Collections.Generic;
using Glimbar.Core.Devices;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record DeckPhoneReading
	{
		public string Name { get; set; }
		public int Percent { get; set; }
		public bool Charging { get; set; }
		public DateTime At { get; set; }

		public DeckPhoneReading(string name, int percent, bool charging, DateTime at)
		{
			Name = name;
			Percent = percent;
			Charging = charging;
			At = at;
		}

		public void Deconstruct(out string name, out int percent, out bool charging, out DateTime at)
		{
			name = Name;
			percent = Percent;
			charging = Charging;
			at = At;
		}
	}

	// Both services publish new device snapshots on changes. Check the phone on each
	// pass as it can expire even if neither service raises a change event.
	internal sealed class BatteryDeviceList
	{
		private IReadOnlyList<BluetoothDeviceInfo>? _bluetooth, _controllers;
		private BluetoothDeviceInfo? _phone;
		private IReadOnlyList<BluetoothDeviceInfo> _items = [];

		internal IReadOnlyList<BluetoothDeviceInfo> Resolve(IReadOnlyList<BluetoothDeviceInfo> bluetooth,
			IReadOnlyList<BluetoothDeviceInfo> controllers, DeckPhoneReading? reading, DateTime utcNow)
		{
			var phone = GetDeckPhoneDevice(reading, bluetooth, utcNow);
			if (controllers.Count == 0 && phone is null) return bluetooth;
			if (ReferenceEquals(bluetooth, _bluetooth) && ReferenceEquals(controllers, _controllers) && phone == _phone)
				return _items;

			var items = new List<BluetoothDeviceInfo>(bluetooth.Count + controllers.Count + (phone.HasValue ? 1 : 0));
			items.AddRange(bluetooth);
			items.AddRange(controllers);
			if (phone is { } device) items.Add(device);
			_bluetooth = bluetooth;
			_controllers = controllers;
			_phone = phone;
			return _items = items.AsReadOnly();
		}
	}

	internal static BluetoothDeviceInfo? GetDeckPhoneDevice(DeckPhoneReading? reading,
		IReadOnlyList<BluetoothDeviceInfo> devices, DateTime now)
	{
		if (reading is null || now - reading.At > DeckPhoneReadingLifetime)
			return null;
		for (int i = 0; i < devices.Count; i++)
			if (devices[i] is { Kind: BatteryDevice.Phone, BatteryPercent: not null }) return null;

		return new BluetoothDeviceInfo("deck:phone", reading.Name, reading.Percent, false, BatteryDevice.Phone, reading.Charging);
	}
}
