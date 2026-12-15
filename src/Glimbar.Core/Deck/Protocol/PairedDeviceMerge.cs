using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public static class PairedDeviceMerge
{
	public static IReadOnlyList<PairedDevice> Merge(IEnumerable<PairedDevice> devices)
	{
		List<PairedDevice> mergedDevices = new List<PairedDevice>();
		mergedDevices.AddRange((from device in devices.Where((PairedDevice device) => device.Name.Trim().Length > 0).GroupBy((PairedDevice device) => (!(device.Container != Guid.Empty)) ? device.Id : device.Container.ToString(), StringComparer.OrdinalIgnoreCase).Select(MergeGroup)
								orderby device.Connected descending, device.Switchable descending
								select device).ThenBy((PairedDevice device) => device.Name, StringComparer.CurrentCultureIgnoreCase));
		return mergedDevices.AsReadOnly();
	}

	private static PairedDevice MergeGroup(IEnumerable<PairedDevice> group)
	{
		PairedDevice[] entries = group.ToArray();
		PairedDevice classifiedDevice = entries.FirstOrDefault((PairedDevice device) => device.Kind != BatteryDevice.Bluetooth);
		PairedDevice mergedDevice = entries[0];
		mergedDevice.Connected = entries.Any((PairedDevice device) => device.Connected);
		mergedDevice.Switchable = entries.Any((PairedDevice device) => device.Switchable);
		mergedDevice.Kind = (classifiedDevice.Id == null) ? entries[0].Kind : classifiedDevice.Kind;
		return mergedDevice;
	}
}
