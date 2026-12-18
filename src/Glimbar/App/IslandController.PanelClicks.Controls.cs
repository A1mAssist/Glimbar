using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleControlClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ControlMore:
				OpenControlList((ControlListKind)hit.Index);
				break;
			case IslandHit.ControlListRow:
				ActivateControlRow(hit.Index);
				break;
			case IslandHit.ControlListClose:
				CloseControlList();
				break;
			case IslandHit.ControlListLink:
				OpenControlSettings();
				break;
			case IslandHit.PowerPlanChip:
				SelectPowerPlanRow(hit.Index);
				break;
			case IslandHit.PowerModeChip:
				SelectPowerMode(hit.Index);
				break;
			case IslandHit.NightLightToggle:
				if (NightLightService.Toggle() is bool nightLight)
				{
					_nightLightEnabled = nightLight;
					InvalidateIsland();
				}
				break;
			case IslandHit.FocusToggle:
				if (FocusAssistController.ToggleFocusAssist() is bool focusAssist)
				{
					_controlsFocusAssist = focusAssist;
					InvalidateIsland();
				}
				break;
			case IslandHit.MuteToggle:
				_audioOutputService.QueueMuteToggle();
				break;
			case IslandHit.BluetoothToggle:
				_bluetoothRadioController.TogglePower();
				break;
			case IslandHit.WiFiToggle:
				_wifiRadioController.TogglePower();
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
			_notifications.Show(GlimbarLocalization.Translate("Power"), mode == "Best power efficiency"
				? GlimbarLocalization.Translate("Windows only allows that on battery.")
				: GlimbarLocalization.Translate("Windows refused that mode."), null, 0f, NoticeGlyph.None);
		}
		_powerModeText = PowerModeService.GetActiveModeName() ?? "";
		InvalidateIsland();
	}

	private void HandleCallClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.MicToggle:
				_audioSessionMonitor.RequestMuteToggle("from the island");
				break;
			case IslandHit.CallOutput:
			case IslandHit.CallInput:
				_devicePickerCardPanel = window.PanelController.CurrentPanel;
				ToggleDevicePicker(hit.Kind == IslandHit.CallOutput ? DevicePickerKind.Output : DevicePickerKind.Input);
				break;
			case IslandHit.DevicePick:
				SelectAudioDevice(hit.Index);
				break;
			case IslandHit.DevicePickerClose:
				_devicePickerState = DevicePickerState.Empty;
				break;
			case IslandHit.CallPreview:
				_callPreview = !_callPreview;
				InvalidateIsland();
				break;
			case IslandHit.CallTestSound:
				MicrophoneTest.PlayTestSound();
				break;
			case IslandHit.CallTestMic:
				ToggleMicrophoneTest();
				break;
			case IslandHit.CallJoin:
				if (hit.Index < _calendarEvents.Count && _calendarEvents[hit.Index].Link is { Length: > 0 } link)
					OpenPath(link);
				break;
		}
	}

	private void ToggleMicrophoneTest()
	{
		if (_microphoneTest.IsRunning())
			_microphoneTest.Stop();
		else if (_microphoneTest.TryStart())
			_micTestUntil = _uptimeStopwatch.Elapsed.TotalSeconds + 12.0;
		else
			_notifications.Show(GlimbarLocalization.Translate("No microphone"),
				GlimbarLocalization.Translate("Windows has no microphone to listen to."), null, 0f, NoticeGlyph.Warning);
	}
}
