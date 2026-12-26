using System.Collections.Generic;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

public record struct ControlsState(
	BrightnessSnapshot Brightness,
	VolumeSnapshot Volume,
	bool NightLight,
	bool NightLightAvailable,
	bool Bluetooth,
	bool BluetoothAvailable,
	bool WiFi,
	bool WiFiAvailable,
	bool FocusAssist,
	bool FocusAssistAvailable,
	PowerSnapshot Power,
	string PowerMode,
	string BatteryDetail,
	IReadOnlyList<ControlTile>? Tiles = null,
	string OutputName = "",
	string InputName = "",
	MicSnapshot Mic = default,
	int? NightLightStrength = null,
	PowerPlanRow? Plans = null)
{
	internal bool AppMixerEnabled { get; init; }
}
