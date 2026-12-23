using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Reminders;
using Glimbar.Core.Security;
using Glimbar.Services.Integrations;

namespace Glimbar.App.Features.Start;

internal sealed class HotkeyCoordinator
{
	private readonly StartCoordinator _start;
	private readonly MediaCoordinator _media;
	private readonly FocusTimerCoordinator _focus;
	private readonly AudioCoordinator _audio;
	private readonly PowerCoordinator _power;
	private readonly ClipboardCoordinator _clipboard;
	private readonly CaptureCoordinator _capture;
	private readonly RemindersCoordinator _reminders;
	private readonly NotificationCoordinator _notifications;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action _invalidateIsland;
	private readonly Action _toggleTaskView;
	// Built after this coordinator; hotkeys are only wired once the lifecycle runs.
	private DisplayCoordinator _display = null!;

	internal HotkeyCoordinator(
		StartCoordinator start,
		MediaCoordinator media,
		FocusTimerCoordinator focus,
		AudioCoordinator audio,
		PowerCoordinator power,
		ClipboardCoordinator clipboard,
		CaptureCoordinator capture,
		RemindersCoordinator reminders,
		NotificationCoordinator notifications,
		IReadOnlyList<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
		Action invalidateIsland,
		Action toggleTaskView)
	{
		_start = start;
		_media = media;
		_focus = focus;
		_audio = audio;
		_power = power;
		_clipboard = clipboard;
		_capture = capture;
		_reminders = reminders;
		_notifications = notifications;
		_islandWindows = islandWindows;
		_uptimeStopwatch = uptimeStopwatch;
		_invalidateIsland = invalidateIsland;
		_toggleTaskView = toggleTaskView;
	}

	internal void AttachDisplay(DisplayCoordinator display) => _display = display;

	internal void HandleGlobalHotkeyAction(string action)
	{
		if (LaunchSlotParser.TryParseSlot(action, out var slotIndex))
		{
			_start.LaunchPinnedApp(slotIndex);
			return;
		}
		switch (action)
		{
			case IslandActionCatalog.TaskView:
				_toggleTaskView();
				return;
			case IslandActionCatalog.ToggleCard:
				if (_display.HiddenByUser)
				{
					_display.HiddenByUser = false;
				}
				else
				{
					IslandWindow window = _islandWindows[0];
					window.SetOpenWithGracePeriod(!window.IsOpen, _uptimeStopwatch.Elapsed.TotalSeconds, "the card's hotkey");
				}
				break;
			case IslandActionCatalog.Launchpad:
				_start.ToggleLaunchpad();
				return;
			case IslandActionCatalog.PlayPause:
				_media.Session.TogglePlayPause();
				break;
			case IslandActionCatalog.Timer:
				_focus.Toggle();
				break;
			case IslandActionCatalog.Hide:
				_display.HiddenByUser = !_display.HiddenByUser;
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
		_invalidateIsland();
	}
}
