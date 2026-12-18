using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Services.Updates;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Tray;

internal sealed class TrayCoordinator
{
	private const int TrayMenuFocusTimer = 6;
	private const int TrayMenuSettings = 8;
	private const int TrayMenuQuit = 9;
	private const int TrayMenuNewReminder = 13;
	private const int TrayMenuPhoneShare = 18;
	private const int TrayMenuQuickLaunch = 19;
	private const int TrayMenuUpdateRestart = 20;
	private const int TrayMenuRestart = 21;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly TrayMenuService _trayMenu;
	private readonly PinnedAppLauncher _pinnedAppLauncher;
	private readonly FocusTimerCoordinator _focus;
	private readonly RemindersCoordinator _reminders;
	private readonly NotificationCoordinator _notifications;
	private readonly Action _openSettingsWindow;
	private readonly Action<string> _requestShutdown;
	private readonly Action<int> _launchPinnedApp;
	private readonly Action _requestRedraw;
	private readonly Action<bool> _setTaskbarMenuOpen;
	private readonly Action<Action> _postToMainThread;
	private readonly Action _showPhoneShare;
	private readonly Func<TaskbarShellHost?> _getTaskbarShellHost;
	private readonly Func<TaskbarOverlayController?, TaskbarScene?> _getTaskbarScene;
	private readonly Func<TaskbarOverlayController?> _getPrimaryOverlay;
	private readonly Func<IReadOnlyList<TaskbarOverlayController>> _getSecondaryOverlays;
	private readonly TaskbarWorkAreaBroker _workAreaBroker;
	private readonly TaskbarGuard _taskbarGuard;
	private readonly TrayIconReader _trayIconReader;
	private readonly Func<bool> _islandHasSideAnchor;
	private readonly Func<bool> _hasForegroundFullscreenContent;

	private readonly Dictionary<TaskbarOverlayController, TrayHoverTracker> _trayHoverTrackers = new();
	private readonly Dictionary<TaskbarOverlayController, TrayPopupWatcher> _trayPopupWatchers = new();
	private readonly TrayHoverTracker _flyoutTrayHoverTracker = new();

	internal TrayCoordinator(
		RuntimeSettingsStore settingsStore,
		TrayMenuService trayMenu,
		PinnedAppLauncher pinnedAppLauncher,
		FocusTimerCoordinator focus,
		RemindersCoordinator reminders,
		NotificationCoordinator notifications,
		Action openSettingsWindow,
		Action<string> requestShutdown,
		Action<int> launchPinnedApp,
		Action requestRedraw,
		Action<bool> setTaskbarMenuOpen,
		Action<Action> postToMainThread,
		Action showPhoneShare,
		Func<TaskbarShellHost?> getTaskbarShellHost,
		Func<TaskbarOverlayController?, TaskbarScene?> getTaskbarScene,
		Func<TaskbarOverlayController?> getPrimaryOverlay,
		Func<IReadOnlyList<TaskbarOverlayController>> getSecondaryOverlays,
		TaskbarWorkAreaBroker workAreaBroker,
		TaskbarGuard taskbarGuard,
		TrayIconReader trayIconReader,
		Func<bool> islandHasSideAnchor,
		Func<bool> hasForegroundFullscreenContent)
	{
		_settingsStore = settingsStore;
		_trayMenu = trayMenu;
		_pinnedAppLauncher = pinnedAppLauncher;
		_focus = focus;
		_reminders = reminders;
		_notifications = notifications;
		_openSettingsWindow = openSettingsWindow;
		_requestShutdown = requestShutdown;
		_launchPinnedApp = launchPinnedApp;
		_requestRedraw = requestRedraw;
		_setTaskbarMenuOpen = setTaskbarMenuOpen;
		_postToMainThread = postToMainThread;
		_showPhoneShare = showPhoneShare;
		_getTaskbarShellHost = getTaskbarShellHost;
		_getTaskbarScene = getTaskbarScene;
		_getPrimaryOverlay = getPrimaryOverlay;
		_getSecondaryOverlays = getSecondaryOverlays;
		_workAreaBroker = workAreaBroker;
		_taskbarGuard = taskbarGuard;
		_trayIconReader = trayIconReader;
		_islandHasSideAnchor = islandHasSideAnchor;
		_hasForegroundFullscreenContent = hasForegroundFullscreenContent;
	}

	internal void HandleTrayMouseButtonUp(uint message)
	{
		bool showMenu;
		switch (message)
		{
			case 514u:
				_openSettingsWindow();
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

	internal void RestoreTaskbarAndRemoveTrayIcon()
	{
		try
		{
			if (_getPrimaryOverlay() is { } primary)
			{
				primary.ReleaseAppBar();
			}
			foreach (TaskbarOverlayController item in _getSecondaryOverlays())
			{
				item.ReleaseAppBar();
			}
			_workAreaBroker.Release();
			_taskbarGuard.RestoreOnQuit();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar on the way out: " + exception.Message);
		}
		_trayIconReader.Dispose();
	}

	internal void ApplyTaskbarAutoHide()
	{
		_taskbarGuard.ApplyAutoHideMode((_settingsStore.Current.HideTaskbar || _getPrimaryOverlay() != null)
			? TaskbarGuard.TaskbarAutoHideMode.Hidden
			: ((_settingsStore.Current.AutoHideTaskbarOnSide && _islandHasSideAnchor())
				? TaskbarGuard.TaskbarAutoHideMode.AutoHide
				: TaskbarGuard.TaskbarAutoHideMode.Normal), _hasForegroundFullscreenContent());
	}

	private void ShowTrayMenu()
	{
		_setTaskbarMenuOpen(true);
		PixelPoint anchor = Win32NativeApi.GetCursorPos(out PixelPoint cursor) ? cursor : default;
		List<TrayMenuItem> list = new List<TrayMenuItem>();
		list.Add(new TrayMenuItem(TrayMenuNewReminder, GlimbarLocalization.Translate("New reminder…")));
		string timerLabel;
		if (_focus.IsActive())
		{
			timerLabel = (_focus.IsPaused ? GlimbarLocalization.Translate("Resume timer") : GlimbarLocalization.Translate("Pause timer"));
		}
		else
		{
			timerLabel = GlimbarLocalization.Translate("Start focus timer");
		}
		list.Add(new TrayMenuItem(TrayMenuFocusTimer, timerLabel));
		List<TrayMenuItem> quickLaunchItems = BuildTrayQuickLaunchItems();
		bool showPhoneShare = _settingsStore.Current.PhoneShare;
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
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(_settingsStore.Current, list,
			command => _postToMainThread(() => HandleOwnTrayMenuCommand(command)),
			anchorPoint: anchor,
			onCommandAtItem: (command, row) =>
			{
				if (command == TrayMenuQuickLaunch)
					_postToMainThread(() => OpenTrayQuickLaunchMenu(row));
				else
					_postToMainThread(() => HandleOwnTrayMenuCommand(command));
			},
			dismissed: () => _postToMainThread(() => _setTaskbarMenuOpen(false))));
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

	private void OpenTrayQuickLaunchMenu(PixelRect opener)
	{
		List<TrayMenuItem> items = BuildTrayQuickLaunchItems();
		if (items.Count == 0)
		{
			_setTaskbarMenuOpen(false);
			return;
		}
		_setTaskbarMenuOpen(true);
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(_settingsStore.Current, items,
			command => _postToMainThread(() =>
			{
				_setTaskbarMenuOpen(false);
				_launchPinnedApp(command - 1);
				_requestRedraw();
			}),
			submenuOf: opener,
			dismissed: () => _postToMainThread(() => _setTaskbarMenuOpen(false))));
	}

	private void HandleOwnTrayMenuCommand(int command)
	{
		_setTaskbarMenuOpen(false);
		switch (command)
		{
			case TrayMenuNewReminder:
				_reminders.ShowNewReminderInput("");
				break;
			case TrayMenuFocusTimer:
				_focus.Toggle();
				break;
			case TrayMenuPhoneShare:
				_showPhoneShare();
				break;
			case TrayMenuUpdateRestart:
				if (GlimbarUpdateService.PendingRestart is { } release)
				{
					GlimbarUpdateService.RequestRestart(release);
					_requestShutdown("installing an update from the tray menu");
				}
				break;
			case TrayMenuRestart:
				if (RestartHandoffService.TryStartReplacementInstance())
				{
					_requestShutdown("restarting from the tray menu");
					return;
				}
				_notifications.Show(GlimbarLocalization.Translate("Restart Glimbar"),
					GlimbarLocalization.Translate("Could not restart Glimbar. Quit and open it again."),
					null, 0f, NoticeGlyph.Warning);
				break;
			case TrayMenuSettings:
				_openSettingsWindow();
				break;
			case TrayMenuQuit:
				_requestShutdown("Quit from the tray menu");
				break;
		}
		_requestRedraw();
	}

	internal void RelayFlyoutTrayHover(FlyoutHover hover)
	{
		SKRectI bounds = new SKRectI(hover.Cell.Left, hover.Cell.Top, hover.Cell.Right, hover.Cell.Bottom);
		TrayHoverTransition transition = hover.Phase == FlyoutHoverPhase.Leave
			? _flyoutTrayHoverTracker.Update(null, default, 0, 0, System.Environment.TickCount64)
			: _flyoutTrayHoverTracker.Update(hover.Key, bounds, hover.CursorX, hover.CursorY, System.Environment.TickCount64);
		ApplyTrayHoverTransition(transition);
	}

	internal void ResetFlyoutTrayHover()
	{
		ApplyTrayHoverTransition(_flyoutTrayHoverTracker.Reset());
	}

	internal void RelayTrayHover(TaskbarOverlayController bar, bool menuOrFlyoutOpen)
	{
		string? iconId = null;
		int processId = 0;
		SKRectI iconBounds = default;
		int slotIndex = bar.GetHoveredSlotIndex();
		if (!menuOrFlyoutOpen && bar.IsVisibleOrRevealing() && slotIndex >= 0
			&& _getTaskbarScene(bar) is { } scene)
		{
			TaskbarSlot slot = bar.GetSlot(slotIndex);
			if (slot.Kind == TaskbarSlotKind.Tray && slot.Index >= 0 && slot.Index < scene.Tray.Count)
			{
				TrayIconState tray = scene.Tray[slot.Index];
				iconId = tray.Id;
				processId = tray.ProcessId;
				iconBounds = bar.GetSlotBounds(slotIndex);
			}
		}
		if (iconId == null && _trayHoverTrackers.TryGetValue(bar, out TrayHoverTracker? existing)
			&& existing.ActiveId == null && !_trayPopupWatchers.ContainsKey(bar))
		{
			return;
		}
		if (!_trayHoverTrackers.TryGetValue(bar, out TrayHoverTracker? tracker))
		{
			if (iconId == null)
			{
				return;
			}
			tracker = new TrayHoverTracker();
			_trayHoverTrackers[bar] = tracker;
		}
		if (iconId == null)
		{
			_trayPopupWatchers.Remove(bar);
		}
		Win32NativeApi.GetCursorPos(out PixelPoint cursor);
		TrayHoverTransition transition = tracker.Update(iconId, iconBounds, cursor.X, cursor.Y, System.Environment.TickCount64);
		if (transition.LeaveId != null)
		{
			if (_trayPopupWatchers.Remove(bar))
			{
				bar.NeedsRedraw = true;
			}
		}
		if (transition.EnterId != null)
		{
			if (processId > 0)
			{
				_trayPopupWatchers[bar] = new TrayPopupWatcher(processId);
			}
			else
			{
				_trayPopupWatchers.Remove(bar);
			}
			bar.NeedsRedraw = true;
		}
		else if (_trayPopupWatchers.TryGetValue(bar, out TrayPopupWatcher? watcher))
		{
			bool wasOpen = watcher.HasPopup;
			bool isOpen = watcher.Poll();
			if (isOpen != wasOpen)
			{
				bar.NeedsRedraw = true;
				if (TaskbarActivator.LoopDebugEnabled)
				{
					AppLogger.Log($"Taskbar: tray app popup {(isOpen ? "shown" : "closed")} for {iconId ?? tracker.ActiveId}");
				}
			}
		}
		ApplyTrayHoverTransition(transition);
	}

	internal bool IsTrayPopupShown(TaskbarOverlayController bar)
	{
		return _trayPopupWatchers.TryGetValue(bar, out TrayPopupWatcher? watcher) && watcher.HasPopup;
	}

	internal void ReleaseAllTrayHover()
	{
		foreach (TrayHoverTracker tracker in _trayHoverTrackers.Values)
		{
			ApplyTrayHoverTransition(tracker.Reset());
		}
		_trayHoverTrackers.Clear();
		_trayPopupWatchers.Clear();
	}

	private void ApplyTrayHoverTransition(TrayHoverTransition transition)
	{
		TaskbarShellHost? shellHost = _getTaskbarShellHost();
		if (shellHost == null)
		{
			return;
		}
		if (transition.LeaveId is { } leaveId)
		{
			shellHost.DispatchTrayHoverLeave(leaveId, transition.LeaveBounds, transition.LeaveX, transition.LeaveY);
		}
		if (transition.EnterId is { } enterId)
		{
			shellHost.DispatchTrayHoverEnter(enterId, transition.EnterBounds, transition.EnterX, transition.EnterY);
		}
		if (transition.MoveId is { } moveId)
		{
			shellHost.DispatchTrayHoverMove(moveId, transition.MoveBounds, transition.MoveX, transition.MoveY);
		}
	}
}
