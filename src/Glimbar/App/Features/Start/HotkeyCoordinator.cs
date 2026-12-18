using System;
using Glimbar.Core.Security;
using Glimbar.Services.Integrations;

namespace Glimbar.App.Features.Start;

internal sealed class HotkeyCoordinator
{
	private readonly Action<int> _launchPinnedApp;
	private readonly Func<bool> _hiddenByUser;
	private readonly Action<bool> _setHiddenByUser;
	private readonly Func<IslandWindow> _islandWindow;
	private readonly Func<double> _uptimeSeconds;
	private readonly Action _togglePlayPause;
	private readonly Action _toggleFocusTimer;
	private readonly Action<string> _requestMuteToggle;
	private readonly Action _switchAudioOutput;
	private readonly Action _showPowerModeNotice;
	private readonly Action _pickScreenColour;
	private readonly Action _takeScreenshot;
	private readonly Action _toggleScreenRecording;
	private readonly Action<string> _showNewReminderInput;
	private readonly Action _removeHoveredNotice;
	private readonly Action _invalidateIsland;

	internal HotkeyCoordinator(
		Action<int> launchPinnedApp,
		Func<bool> hiddenByUser,
		Action<bool> setHiddenByUser,
		Func<IslandWindow> islandWindow,
		Func<double> uptimeSeconds,
		Action togglePlayPause,
		Action toggleFocusTimer,
		Action<string> requestMuteToggle,
		Action switchAudioOutput,
		Action showPowerModeNotice,
		Action pickScreenColour,
		Action takeScreenshot,
		Action toggleScreenRecording,
		Action<string> showNewReminderInput,
		Action removeHoveredNotice,
		Action invalidateIsland)
	{
		_launchPinnedApp = launchPinnedApp;
		_hiddenByUser = hiddenByUser;
		_setHiddenByUser = setHiddenByUser;
		_islandWindow = islandWindow;
		_uptimeSeconds = uptimeSeconds;
		_togglePlayPause = togglePlayPause;
		_toggleFocusTimer = toggleFocusTimer;
		_requestMuteToggle = requestMuteToggle;
		_switchAudioOutput = switchAudioOutput;
		_showPowerModeNotice = showPowerModeNotice;
		_pickScreenColour = pickScreenColour;
		_takeScreenshot = takeScreenshot;
		_toggleScreenRecording = toggleScreenRecording;
		_showNewReminderInput = showNewReminderInput;
		_removeHoveredNotice = removeHoveredNotice;
		_invalidateIsland = invalidateIsland;
	}

	internal void HandleGlobalHotkeyAction(string action)
	{
		if (LaunchSlotParser.TryParseSlot(action, out var slotIndex))
		{
			_launchPinnedApp(slotIndex);
			return;
		}
		switch (action)
		{
			case IslandActionCatalog.ToggleCard:
				if (_hiddenByUser())
					_setHiddenByUser(false);
				else
				{
					IslandWindow window = _islandWindow();
					window.SetOpenWithGracePeriod(!window.IsOpen, _uptimeSeconds(), "the card's hotkey");
				}
				break;
			case IslandActionCatalog.PlayPause:
				_togglePlayPause();
				break;
			case IslandActionCatalog.Timer:
				_toggleFocusTimer();
				break;
			case IslandActionCatalog.Hide:
				_setHiddenByUser(!_hiddenByUser());
				break;
			case IslandActionCatalog.MicMute:
				_requestMuteToggle("by the mic hotkey");
				break;
			case IslandActionCatalog.Output:
				_switchAudioOutput();
				break;
			case IslandActionCatalog.PowerMode:
				_showPowerModeNotice();
				break;
			case IslandActionCatalog.ColorPick:
				_pickScreenColour();
				break;
			case IslandActionCatalog.Screenshot:
				_takeScreenshot();
				break;
			case IslandActionCatalog.ScreenRecord:
				_toggleScreenRecording();
				break;
			case IslandActionCatalog.NewReminder:
				_showNewReminderInput("");
				break;
			case "delete-hovered":
				_removeHoveredNotice();
				break;
		}
		_invalidateIsland();
	}
}
