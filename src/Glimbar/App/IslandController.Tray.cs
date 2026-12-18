using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Services.Updates;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int TrayMenuFocusTimer = 6;
	private const int TrayMenuSettings = 8;
	private const int TrayMenuQuit = 9;
	private const int TrayMenuNewReminder = 13;
	private const int TrayMenuPhoneShare = 18;
	private const int TrayMenuQuickLaunch = 19;
	private const int TrayMenuUpdateRestart = 20;
	private const int TrayMenuRestart = 21;

	private void HandleTrayMouseButtonUp(uint message)
	{
		bool showMenu;
		switch (message)
		{
			case 514u:
				OpenSettingsWindow();
				return;
			case 123u:
			case 517u:
				showMenu = true;
				break;
			default:
				showMenu = false;
				break;
		}
		if (showMenu)
		{
			ShowTrayMenu();
		}
	}

	public void RestoreTaskbarAndRemoveTrayIcon()
	{
		try
		{
			foreach (TaskbarOverlayController item in GetTaskbarOverlays())
			{
				item.ReleaseAppBar();
			}
			_taskbarWorkAreaBroker.Release();
			_taskbarGuard.RestoreOnQuit();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar on the way out: " + exception.Message);
		}
		_trayIconReader.Dispose();
	}

	private void ApplyTaskbarAutoHide()
	{
		_taskbarGuard.ApplyAutoHideMode((_settings.HideTaskbar || _primaryTaskbarOverlay != null) ? TaskbarGuard.TaskbarAutoHideMode.Hidden : ((_settings.AutoHideTaskbarOnSide && _islandWindows.Any((IslandWindow islandWindow) => islandWindow.HasSideAnchor)) ? TaskbarGuard.TaskbarAutoHideMode.AutoHide : TaskbarGuard.TaskbarAutoHideMode.Normal), HasForegroundFullscreenContent());
	}

	private void ShowTrayMenu()
	{
		SetTaskbarMenuOpen(true);
		PixelPoint anchor = Win32NativeApi.GetCursorPos(out PixelPoint cursor) ? cursor : default;
		List<TrayMenuItem> list = new List<TrayMenuItem>();
		list.Add(new TrayMenuItem(TrayMenuNewReminder, GlimbarLocalization.Translate("New reminder…")));
		string timerLabel;
		if (_focusTimer.IsActive())
		{
			timerLabel = (_focusTimer.IsPaused ? GlimbarLocalization.Translate("Resume timer") : GlimbarLocalization.Translate("Pause timer"));
		}
		else
		{
			timerLabel = GlimbarLocalization.Translate("Start focus timer");
		}
		list.Add(new TrayMenuItem(TrayMenuFocusTimer, timerLabel));
		List<TrayMenuItem> quickLaunchItems = BuildTrayQuickLaunchItems();
		bool showPhoneShare = _settings.PhoneShare;
		if (showPhoneShare || quickLaunchItems.Count > 0)
		{
			list.Add(TrayMenuItem.Separator);
			if (showPhoneShare)
				list.Add(new TrayMenuItem(TrayMenuPhoneShare, GlimbarLocalization.Translate("Send to phone…")));
			if (quickLaunchItems.Count > 0)
				list.Add(new TrayMenuItem(TrayMenuQuickLaunch, GlimbarLocalization.Translate("Quick launch"), hasSubmenu: true));
		}
		list.Add(TrayMenuItem.Separator);
		if (GlimbarUpdateService.IsManagedCopy && GlimbarUpdateService.PendingRestart is { } release)
			list.Add(new TrayMenuItem(TrayMenuUpdateRestart,
				GlimbarLocalization.TranslateFormat("Restart and update to {0}", release.Version.ToString())));
		else
			list.Add(new TrayMenuItem(TrayMenuRestart, GlimbarLocalization.Translate("Restart Glimbar")));
		list.Add(new TrayMenuItem(TrayMenuSettings, GlimbarLocalization.Translate("Settings…")));
		list.Add(new TrayMenuItem(TrayMenuQuit, GlimbarLocalization.Translate("Quit Glimbar")));
		UiDispatcher.Post(() => WindowServices.TrayMenu.ShowTrayMenu(_settings, list,
			command => PostToMainThread(() => HandleOwnTrayMenuCommand(command)),
			anchorPoint: anchor,
			onCommandAtItem: (command, row) =>
			{
				if (command == TrayMenuQuickLaunch)
					PostToMainThread(() => OpenTrayQuickLaunchMenu(row));
				else
					PostToMainThread(() => HandleOwnTrayMenuCommand(command));
			},
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private List<TrayMenuItem> BuildTrayQuickLaunchItems()
	{
		List<TrayMenuItem> items = new List<TrayMenuItem>();
		for (int index = 0; index < _pinnedAppLauncher.Slots.Count; index++)
		{
			var slot = _pinnedAppLauncher.Slots[index];
			if (slot.IsEmpty)
				continue;
			string label = slot.Label.Length > 0 ? slot.Label : slot.Path;
			items.Add(new TrayMenuItem(index + 1, label));
		}
		return items;
	}

	private void OpenTrayQuickLaunchMenu(Glimbar.Core.Clipboard.PixelRect opener)
	{
		List<TrayMenuItem> items = BuildTrayQuickLaunchItems();
		if (items.Count == 0)
		{
			SetTaskbarMenuOpen(false);
			return;
		}
		SetTaskbarMenuOpen(true);
		UiDispatcher.Post(() => WindowServices.TrayMenu.ShowTrayMenu(_settings, items,
			command => PostToMainThread(() =>
			{
				SetTaskbarMenuOpen(false);
				LaunchPinnedApp(command - 1);
				_redraw.Request();
			}),
			submenuOf: opener,
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private void HandleOwnTrayMenuCommand(int command)
	{
		SetTaskbarMenuOpen(false);
		switch (command)
		{
			case TrayMenuNewReminder:
				_reminders.ShowNewReminderInput("");
				break;
			case TrayMenuFocusTimer:
				ToggleFocusTimer();
				break;
			case TrayMenuPhoneShare:
				_hiddenByUser = false;
				_phoneShare.Open(IslandWindow, false, _uptimeStopwatch.Elapsed.TotalSeconds);
				break;
			case TrayMenuUpdateRestart:
				if (GlimbarUpdateService.PendingRestart is { } release)
				{
					GlimbarUpdateService.RequestRestart(release);
					RequestShutdown("installing an update from the tray menu");
				}
				break;
			case TrayMenuRestart:
				if (RestartHandoffService.TryStartReplacementInstance())
				{
					RequestShutdown("restarting from the tray menu");
					return;
				}
				ShowNotification(GlimbarLocalization.Translate("Restart Glimbar"),
					GlimbarLocalization.Translate("Could not restart Glimbar. Quit and open it again."),
					null, 0f, NoticeGlyph.Warning);
				break;
			case TrayMenuSettings:
				OpenSettingsWindow();
				break;
			case TrayMenuQuit:
				RequestShutdown("Quit from the tray menu");
				break;
		}
		_redraw.Request();
	}
}
