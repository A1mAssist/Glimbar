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
				_audioSessionMonitor.RequestMuteToggle("by the mic hotkey");
				break;
			case IslandActionCatalog.ObsRecord:
				_obsClient.ToggleRecording();
				break;
			case IslandActionCatalog.ObsStream:
				_obsClient.ToggleStreaming();
				break;
			case IslandActionCatalog.Output:
				SwitchDefaultAudioOutput();
				break;
			case IslandActionCatalog.PowerMode:
				ShowPowerModeNotice();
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
				ShowNewReminderInput("");
				break;
			case IslandActionCatalog.ChatDrawer:
				if (HasChatCredentials(_settings))
					ShowChatDrawer();
				break;
			case "delete-hovered":
				if (GetHoveredNotice() is { } hovered)
					RemoveNotice(hovered);
				break;
		}
		InvalidateIsland();
	}
}
