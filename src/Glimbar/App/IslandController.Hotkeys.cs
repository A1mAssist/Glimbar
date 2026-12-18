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
				ToggleFocusTimer();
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
				PickScreenColour();
				break;
			case IslandActionCatalog.Screenshot:
				TakeScreenshot();
				break;
			case IslandActionCatalog.ScreenRecord:
				ToggleScreenRecording();
				break;
			case IslandActionCatalog.NewReminder:
				_reminders.ShowNewReminderInput("");
				break;
			case "delete-hovered":
				if (GetHoveredNotice() is { } hovered)
					RemoveNotice(hovered);
				break;
		}
		InvalidateIsland();
	}
}
