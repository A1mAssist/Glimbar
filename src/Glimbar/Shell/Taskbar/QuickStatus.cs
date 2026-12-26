using Glimbar.Platform.Windows;

namespace Glimbar.Shell.Taskbar;

public record struct QuickStatus(NetworkSnapshot Network, float Volume, bool Muted, bool HasBattery, int BatteryPercent, bool Charging, bool PluggedIn = false)
{
	internal bool? BluetoothOn { get; init; }
}
