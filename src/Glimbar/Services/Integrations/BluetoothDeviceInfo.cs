using Glimbar.Core.Devices;

namespace Glimbar.Services.Integrations;

public record struct BluetoothDeviceInfo(string Id, string Name, int? BatteryPercent, bool IsAudio, BatteryDevice Kind = BatteryDevice.Bluetooth, bool Charging = false, bool Stale = false)
{
	public System.Guid Container { get; init; }
}
