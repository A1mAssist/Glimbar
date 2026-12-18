using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleGlobalHotkeyAction(string action)
	{
		if (global::Glimbar.Core.Security.LaunchSlotParser.TryParseSlot(action, out var slotIndex))
		{
			LaunchPinnedApp(slotIndex);
			return;
		}
		switch (action)
		{
			case IslandActionCatalog.ToggleCard:
				if (_hiddenByUser)
					_hiddenByUser = false;
				else
				{
					IslandWindow window = IslandWindow;
					window.SetOpenWithGracePeriod(!window.IsOpen, _uptimeStopwatch.Elapsed.TotalSeconds, "the card's hotkey");
				}
				break;
			case IslandActionCatalog.PlayPause:
				_mediaSession.TogglePlayPause();
				break;
			case IslandActionCatalog.Timer:
				_focus.Toggle();
				break;
			case IslandActionCatalog.Hide:
				_hiddenByUser = !_hiddenByUser;
				break;
			case IslandActionCatalog.MicMute:
				_audio.RequestMuteToggle("by the mic hotkey");
				break;
			case IslandActionCatalog.Output:
				_audio.SwitchDefaultAudioOutput();
				break;
			case IslandActionCatalog.PowerMode:
				_power.ShowPowerModeNotice();
				break;
			case IslandActionCatalog.ColorPick:
				_clipboard.PickScreenColour();
				break;
			case IslandActionCatalog.Screenshot:
				_capture.TakeScreenshot();
				break;
			case IslandActionCatalog.ScreenRecord:
				_capture.ToggleScreenRecording();
				break;
			case IslandActionCatalog.NewReminder:
				_reminders.ShowNewReminderInput("");
				break;
			case "delete-hovered":
				if (_notifications.GetHoveredNotice() is { } hovered)
					_notifications.RemoveNotice(hovered);
				break;
		}
		InvalidateIsland();
	}
}
