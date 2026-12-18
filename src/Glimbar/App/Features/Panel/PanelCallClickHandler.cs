using System;
using System.Collections.Generic;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelCallClickHandler(
	Action<string> requestMuteToggle,
	Action<CardPanel> setDevicePickerCardPanel,
	Action<DevicePickerKind> toggleDevicePicker,
	Action<int> selectAudioDevice,
	Action clearDevicePickerState,
	Func<bool> getCallPreview,
	Action<bool> setCallPreview,
	Action invalidateIsland,
	Func<IReadOnlyList<CalendarEvent>> getCalendarEvents,
	Action<string> openPath,
	MicrophoneTest microphoneTest,
	Func<double> elapsedSeconds,
	Action<double> setMicTestUntil,
	Action<string, string, Action?, float, NoticeGlyph> showNotification)
{
	internal void HandleCallClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.MicToggle:
				requestMuteToggle("from the island");
				break;
			case IslandHit.CallOutput:
			case IslandHit.CallInput:
				setDevicePickerCardPanel(window.PanelController.CurrentPanel);
				toggleDevicePicker(hit.Kind == IslandHit.CallOutput ? DevicePickerKind.Output : DevicePickerKind.Input);
				break;
			case IslandHit.DevicePick:
				selectAudioDevice(hit.Index);
				break;
			case IslandHit.DevicePickerClose:
				clearDevicePickerState();
				break;
			case IslandHit.CallPreview:
				setCallPreview(!getCallPreview());
				invalidateIsland();
				break;
			case IslandHit.CallTestSound:
				MicrophoneTest.PlayTestSound();
				break;
			case IslandHit.CallTestMic:
				ToggleMicrophoneTest();
				break;
			case IslandHit.CallJoin:
				IReadOnlyList<CalendarEvent> events = getCalendarEvents();
				if (hit.Index < events.Count && events[hit.Index].Link is { Length: > 0 } link)
					openPath(link);
				break;
		}
	}

	private void ToggleMicrophoneTest()
	{
		if (microphoneTest.IsRunning())
			microphoneTest.Stop();
		else if (microphoneTest.TryStart())
			setMicTestUntil(elapsedSeconds() + 12.0);
		else
			showNotification(GlimbarLocalization.Translate("No microphone"),
				GlimbarLocalization.Translate("Windows has no microphone to listen to."), null, 0f, NoticeGlyph.Warning);
	}
}
