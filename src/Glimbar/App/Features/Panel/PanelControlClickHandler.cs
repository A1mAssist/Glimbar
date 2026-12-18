using System;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelControlClickHandler(
	Action<ControlListKind> openControlList,
	Action<int> activateControlRow,
	Action closeControlList,
	Action openControlSettings,
	Action<int> selectPowerPlanRow,
	Action<bool> setNightLightEnabled,
	Action<bool> setFocusAssist,
	Action muteToggle,
	Action bluetoothToggle,
	Action wifiToggle,
	Action<string> setPowerModeText,
	Action<string, string, Action?, float, NoticeGlyph> showNotification,
	Action invalidateIsland)
{
	internal void HandleControlClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ControlMore:
				openControlList((ControlListKind)hit.Index);
				break;
			case IslandHit.ControlListRow:
				activateControlRow(hit.Index);
				break;
			case IslandHit.ControlListClose:
				closeControlList();
				break;
			case IslandHit.ControlListLink:
				openControlSettings();
				break;
			case IslandHit.PowerPlanChip:
				selectPowerPlanRow(hit.Index);
				break;
			case IslandHit.PowerModeChip:
				SelectPowerMode(hit.Index);
				break;
			case IslandHit.NightLightToggle:
				if (NightLightService.Toggle() is bool nightLight)
				{
					setNightLightEnabled(nightLight);
					invalidateIsland();
				}
				break;
			case IslandHit.FocusToggle:
				if (FocusAssistController.ToggleFocusAssist() is bool focusAssist)
				{
					setFocusAssist(focusAssist);
					invalidateIsland();
				}
				break;
			case IslandHit.MuteToggle:
				muteToggle();
				break;
			case IslandHit.BluetoothToggle:
				bluetoothToggle();
				break;
			case IslandHit.WiFiToggle:
				wifiToggle();
				break;
		}
	}

	private void SelectPowerMode(int index)
	{
		if (index < 0 || index >= PowerModeService.ModeOptions.Length)
			return;

		string mode = PowerModeService.ModeOptions[index].Name;
		if (!PowerModeService.TrySetMode(mode))
		{
			showNotification(GlimbarLocalization.Translate("Power"), mode == "Best power efficiency"
				? GlimbarLocalization.Translate("Windows only allows that on battery.")
				: GlimbarLocalization.Translate("Windows refused that mode."), null, 0f, NoticeGlyph.None);
		}
		setPowerModeText(PowerModeService.GetActiveModeName() ?? "");
		invalidateIsland();
	}
}
