using Glimbar.Core.Devices;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

public record struct ControlListRow(string Title, string Detail = "", bool Active = false, bool Busy = false, bool Locked = false, int Bars = 0, BatteryDevice Device = BatteryDevice.Bluetooth, string Hover = "")
{
	internal AppVolume? Audio { get; init; }
	internal bool OpensSettings { get; init; }
}
