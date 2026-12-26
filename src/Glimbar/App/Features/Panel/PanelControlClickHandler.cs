using System;
using Glimbar.App.Features.Connectivity;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelControlClickHandler(
	ControlListCoordinator controlList,
	QuickSettingsCoordinator quickSettings,
	PowerCoordinator power,
	AudioCoordinator audio,
	DeviceConnectivityCoordinator connectivity)
{
	internal void HandleControlClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ControlMore:
				controlList.Open((ControlListKind)hit.Index);
				break;
			case IslandHit.ControlListRow:
				controlList.ActivateRow(hit.Index);
				break;
			case IslandHit.ControlListClose:
				controlList.Close();
				break;
			case IslandHit.ControlListLink:
				controlList.OpenSettings();
				break;
			case IslandHit.PowerPlanChip:
				controlList.ActivatePowerPlanChip(hit.Index);
				break;
			case IslandHit.PowerModeChip:
				power.SelectPowerMode(hit.Index);
				break;
			case IslandHit.NightLightToggle:
				quickSettings.ToggleNightLight();
				break;
			case IslandHit.FocusToggle:
				quickSettings.ToggleFocusAssist();
				break;
			case IslandHit.MuteToggle:
				audio.QueueMuteToggle();
				break;
			case IslandHit.AppMute:
				audio.ToggleAppMute(hit.Index);
				break;
			case IslandHit.BluetoothToggle:
				connectivity.ToggleBluetoothPower();
				break;
			case IslandHit.WiFiToggle:
				connectivity.ToggleWifiPower();
				break;
		}
	}
}
