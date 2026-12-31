using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Input;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Start;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Services.Updates;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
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
  private readonly SettingsCoordinator _settingsCoordinator;
  private readonly StartCoordinator _start;
  private readonly TaskbarMenuCoordinator _taskbarMenu;
	private readonly Action<Action> _postToMainThread;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Stopwatch _uptimeStopwatch;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly TaskbarSceneCoordinator _taskbarScenes;
	private readonly TaskbarGuard _taskbarGuard;
	private readonly TrayIconReader _trayIconReader;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private LifecycleCoordinator _lifecycle = null!;

	private readonly Dictionary<TaskbarOverlayController, TrayHoverTracker> _trayHoverTrackers = new();
	private readonly Dictionary<TaskbarOverlayController, TrayPopupWatcher> _trayPopupWatchers = new();
	private readonly TrayHoverTracker _flyoutTrayHoverTracker = new();
	private PackageChangeMonitor? _packageChangeMonitor;

	internal TrayCoordinator(
		RuntimeSettingsStore settingsStore,
		TrayMenuService trayMenu,
		PinnedAppLauncher pinnedAppLauncher,
		FocusTimerCoordinator focus,
		RemindersCoordinator reminders,
		NotificationCoordinator notifications,
    SettingsCoordinator settingsCoordinator,
    StartCoordinator start,
    TaskbarMenuCoordinator taskbarMenu,
		Action<Action> postToMainThread,
		PhoneShareCoordinator phoneShare,
		IReadOnlyList<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
    TaskbarOverlayCoordinator taskbarOverlays,
    TaskbarSceneCoordinator taskbarScenes,
		TaskbarGuard taskbarGuard,
		TrayIconReader trayIconReader)
	{
		_settingsStore = settingsStore;
		_trayMenu = trayMenu;
		_pinnedAppLauncher = pinnedAppLauncher;
		_focus = focus;
		_reminders = reminders;
		_notifications = notifications;
    _settingsCoordinator = settingsCoordinator;
    _start = start;
    _taskbarMenu = taskbarMenu;
		_postToMainThread = postToMainThread;
		_phoneShare = phoneShare;
		_islandWindows = islandWindows;
		_uptimeStopwatch = uptimeStopwatch;
    _taskbarOverlays = taskbarOverlays;
    _taskbarScenes = taskbarScenes;
		_taskbarGuard = taskbarGuard;
		_trayIconReader = trayIconReader;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw, LifecycleCoordinator lifecycle)
	{
		_display = display;
		_redraw = redraw;
		_lifecycle = lifecycle;
	}

	private void ShowPhoneShare()
	{
		_display.HiddenByUser = false;
		_phoneShare.Open(_islandWindows[0], false, _uptimeStopwatch.Elapsed.TotalSeconds);
	}

	internal void HandleTrayMouseButtonUp(uint message)
	{
		bool showMenu;
		switch (message)
		{
			case 514u:
        _settingsCoordinator.OpenSettingsWindow();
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

	internal void BindWindow(IslandWindow window)
	{
		_trayIconReader.RegisterIcon(window.Overlay.Handle, "Glimbar", window.Overlay.Dpi);
		window.Overlay.TrayIconMessage += HandleTrayMouseButtonUp;
		window.Overlay.TaskbarCreated += _trayIconReader.ReRegisterIcon;
		window.Overlay.TaskbarCreated += _taskbarOverlays.OnNativeTaskbarCreated;
		window.Overlay.DpiChanged += _trayIconReader.UpdateDpi;
	}

	internal void BindSessionRecovery(IslandWindow window)
	{
		window.Overlay.SessionEnded += _taskbarGuard.RestoreForSessionEnd;
		window.Overlay.SessionEndCanceled += _taskbarGuard.CancelSessionEnd;
		window.Overlay.SessionEnded += ReleaseTaskbarWorkArea;
		_packageChangeMonitor = new PackageChangeMonitor(autoHideEnabled =>
		{
			_taskbarGuard.RestoreForPackageChange(autoHideEnabled);
			_postToMainThread(() =>
			{
				_taskbarGuard.RestoreForPackageChange(autoHideEnabled);
				ReleaseTaskbarWorkArea();
			});
		});
	}

	private void ReleaseTaskbarWorkArea() => _taskbarOverlays.ReleaseTaskbarWorkArea();

	internal void DisposeTrayIconReader() => _trayIconReader.Dispose();

	internal void DisposeTaskbarGuard()
	{
		_packageChangeMonitor?.Dispose();
		_taskbarGuard.Dispose();
	}

	internal void RestoreTaskbarAndRemoveTrayIcon()
	{
		try
		{
			ReleaseTaskbarWorkArea();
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
		var mode = WindowsTaskbarMode(_settingsStore.Current, _taskbarOverlays.PrimaryOverlay != null,
			_taskbarOverlays.MacMenuBar is { TrayHostBounds.IsEmpty: false }, _islandWindows.Any(window => window.HasSideAnchor));
		_taskbarGuard.ApplyAutoHideMode(mode, _display.HasForegroundFullscreenContent());
	}

	internal static TaskbarGuard.TaskbarAutoHideMode WindowsTaskbarMode(AppSettings settings, bool dockReady,
		bool menuReady, bool sideIsland)
	{
		if (settings.HideTaskbar || dockReady) return TaskbarGuard.TaskbarAutoHideMode.Hidden;
		if (settings.AutoHideTaskbarOnSide && sideIsland || menuReady && settings.MenuBarAutoHidesWindowsTaskbar)
			return TaskbarGuard.TaskbarAutoHideMode.AutoHide;
		return TaskbarGuard.TaskbarAutoHideMode.Normal;
	}

	private const int DesktopStart = 1, DesktopLaunchpad = 2, DesktopTaskView = 3, DesktopShow = 4;
	private const int DesktopRestart = 22, DesktopShutDown = 23;

	internal static List<TrayMenuItem> DesktopMenuItems(bool showLaunchpad)
	{
		List<TrayMenuItem> items = [new(DesktopStart, GlimbarLocalization.Translate("Start"))];
		if (showLaunchpad) items.Add(new(DesktopLaunchpad, GlimbarLocalization.Translate("Launchpad")));
		items.Add(new(DesktopTaskView, GlimbarLocalization.Translate("Task view")));
		items.Add(new(DesktopShow, GlimbarLocalization.Translate("Show desktop")));
		items.Add(TrayMenuItem.Separator);
		items.Add(new(TrayMenuSettings, GlimbarLocalization.Translate("Settings…")));
		items.Add(TrayMenuItem.Separator);
		items.Add(new(DesktopRestart, GlimbarLocalization.Translate("Restart"), hasSubmenu: true));
		items.Add(new(DesktopShutDown, GlimbarLocalization.Translate("Shut down"), hasSubmenu: true));
		return items;
	}

	internal void ShowDesktopMenu(SKRectI slot, Action toggleTaskView)
	{
		var settings = _settingsStore.Current;
		void Show(List<TrayMenuItem> items, Action<int> select)
		{
			if (_taskbarOverlays.Cards is { } cards) cards.ShowDesktopMenu(slot, items, settings, select);
			else _taskbarMenu.ShowTaskbarPopupMenu(items, select, new PixelPoint { X = slot.Left, Y = slot.MidY });
		}
		void Select(int command)
		{
			switch (command)
			{
				case DesktopStart: _start.OpenStartMenu(); break;
				case DesktopLaunchpad:
					// Finish dismissing the popup before Launchpad records its foreground owner.
					_taskbarOverlays.Cards?.Close();
					_start.ToggleLaunchpad();
					break;
				case DesktopTaskView: toggleTaskView(); break;
				case DesktopShow: TaskbarDesktopMinimizer.ToggleDesktop(); break;
				case TrayMenuSettings: _settingsCoordinator.OpenSettingsWindow(); break;
				case DesktopRestart: PowerActionService.Restart(); break;
				case DesktopShutDown: PowerActionService.ShutDown(); break;
			}
		}
		ShowDesktopMenu(settings, Show, Select);
	}

	internal static void ShowDesktopMenu(AppSettings settings, Action<List<TrayMenuItem>, Action<int>> show, Action<int> select)
	{
		var items = DesktopMenuItems(settings.LaunchpadEnabled && settings.LaunchpadOnTaskbar);
		show(items, command =>
		{
			if (command is not (DesktopRestart or DesktopShutDown))
			{
				select(command);
				return;
			}

			string action = items.First(item => item.Id == command).Text;
			string question = TrayCardView.L(GlimbarLocalization.Translate("Now") + action + "？", action + " Windows now?");
			const int prompt = -1, cancel = -2, confirm = -3;
			show([
				new(prompt, question, enabled: false),
				TrayMenuItem.Separator,
				new(cancel, GlimbarLocalization.Translate("Cancel")),
				new(confirm, action)
			], answer => { if (answer == confirm) select(command); });
		});
	}

	internal void ShowTrayMenu()
	{
		_taskbarMenu.SetTaskbarMenuOpen(true);
		PixelPoint anchor = Win32NativeApi.GetCursorPos(out PixelPoint cursor) ? cursor : default;
		var clearOf = _taskbarMenu.MenuExclusion(anchor, includeDock: false);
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
			clearOf: clearOf, anchorPoint: anchor,
			onCommandAtItem: (command, row) =>
			{
				if (command == TrayMenuQuickLaunch)
					_postToMainThread(() => OpenTrayQuickLaunchMenu(row));
				else
					_postToMainThread(() => HandleOwnTrayMenuCommand(command));
			},
      dismissed: () => _postToMainThread(() => _taskbarMenu.SetTaskbarMenuOpen(false))));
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
      _taskbarMenu.SetTaskbarMenuOpen(false);
			return;
		}
    _taskbarMenu.SetTaskbarMenuOpen(true);
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(_settingsStore.Current, items,
			command => _postToMainThread(() =>
			{
        _taskbarMenu.SetTaskbarMenuOpen(false);
        _start.LaunchPinnedApp(command - 1);
				_redraw.Request();
			}),
			submenuOf: opener,
      dismissed: () => _postToMainThread(() => _taskbarMenu.SetTaskbarMenuOpen(false))));
	}

	private void HandleOwnTrayMenuCommand(int command)
	{
    _taskbarMenu.SetTaskbarMenuOpen(false);
		switch (command)
		{
			case TrayMenuNewReminder:
				_reminders.ShowNewReminderInput("");
				break;
			case TrayMenuFocusTimer:
				_focus.Toggle();
				break;
			case TrayMenuPhoneShare:
				ShowPhoneShare();
				break;
			case TrayMenuUpdateRestart:
				if (GlimbarUpdateService.PendingRestart is { } release)
				{
					GlimbarUpdateService.RequestRestart(release);
					_lifecycle.RequestShutdown("installing an update from the tray menu");
				}
				break;
			case TrayMenuRestart:
				if (RestartHandoffService.TryStartReplacementInstance())
				{
					_lifecycle.RequestShutdown("restarting from the tray menu");
					return;
				}
				_notifications.Show(GlimbarLocalization.Translate("Restart Glimbar"),
					GlimbarLocalization.Translate("Could not restart Glimbar. Quit and open it again."),
					null, 0f, NoticeGlyph.Warning);
				break;
			case TrayMenuSettings:
        _settingsCoordinator.OpenSettingsWindow();
				break;
			case TrayMenuQuit:
				_lifecycle.RequestShutdown("Quit from the tray menu");
				break;
		}
		_redraw.Request();
	}

	internal static (string Id, SKRectI Bounds)? HitTrayIcon(IReadOnlyList<(string Id, SKRectI Bounds)> visible, PixelPoint point)
	{
		for (int i = 0; i < visible.Count; i++)
			if (visible[i].Bounds.Contains(point.X, point.Y)) return visible[i];
		return null;
	}

	internal IReadOnlyList<(string Id, SKRectI Bounds)> MenuBarTrayPlacements(MacMenuBarWindow menu, TaskbarScene scene)
	{
		var strip = menu.TrayHostBounds;
		var fallback = menu.TrayMoreBounds ?? new SKRectI(Math.Max(strip.Left, strip.Right - strip.Height), strip.Top, strip.Right, strip.Bottom);
		return TrayPlacementsWithOverflow(scene.Tray, menu.TrayIconPlacements, fallback);
	}

	// Publish every callback id to the shell, but keep the overflow entries out of hit-testing.
	internal static IReadOnlyList<(string Id, SKRectI Bounds)> TrayPlacementsWithOverflow(IReadOnlyList<TrayIconState> tray,
		IReadOnlyList<(string Id, SKRectI Bounds)> visible, SKRectI fallback)
	{
		if (tray.Count == visible.Count) return visible;
		var placements = new List<(string, SKRectI)>(tray.Count);
		placements.AddRange(visible);
		foreach (var hidden in TaskbarFlyoutCoordinator.MenuBarOverflow(tray, visible))
			placements.Add((hidden.Id, fallback));
		return placements;
	}

	internal void InvokeMenuBarTray(TaskbarSlot slot, SKRectI bounds, bool right, TaskbarFlyoutCoordinator flyouts)
	{
		if (_taskbarScenes.PrimaryScene is not { } scene) return;
		if (slot.Kind == TaskbarSlotKind.TrayMore)
		{
			var center = new SKPointI(bounds.MidX, bounds.MidY);
			if (right) _taskbarMenu.HandleTaskbarSlotContextMenu(scene, slot, center);
			else flyouts.ShowTrayIconFlyout(scene, new TaskbarPress(slot, TaskbarButton.Left, false, bounds, center));
			return;
		}
		if (slot.Kind != TaskbarSlotKind.Tray || _taskbarOverlays.ShellHost is not { } shell) return;
		var button = right ? MouseButton.Right : MouseButton.Left;
		shell.DispatchTrayMouseButton(slot.Key, button, true, bounds);
		shell.DispatchTrayMouseButton(slot.Key, button, false, bounds);
	}

	internal void BindMenuBarTray(MacMenuBarWindow menu, TaskbarFlyoutCoordinator flyouts, TaskbarLayoutCoordinator layout)
	{
		if (_taskbarOverlays.PrimaryContext is not { } bar) return;
		TaskbarPress? pressed = null;
		bool dragging = false;
		menu.PreviewMouseDown += (_, e) =>
		{
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right) || pressed != null ||
				!Win32NativeApi.GetCursorPos(out var point)) return;
			var icon = HitTrayIcon(menu.TrayIconPlacements, point);
			if (icon == null && menu.TrayMoreBounds?.Contains(point.X, point.Y) != true) return;
			var bounds = icon?.Bounds ?? menu.TrayMoreBounds!.Value;
			var slot = new TaskbarSlot(icon == null ? TaskbarSlotKind.TrayMore : TaskbarSlotKind.Tray, bounds.Width, Key: icon?.Id ?? "");
			e.Handled = true;
			_taskbarOverlays.Cards?.CloseMenuBarCard();
			if (!menu.CaptureMouse()) return;
			pressed = new TaskbarPress(slot, e.ChangedButton == MouseButton.Left ? TaskbarButton.Left : TaskbarButton.Right,
				false, bounds, new SKPointI(point.X, point.Y));
		};
		menu.PreviewMouseMove += (_, e) =>
		{
			if (pressed is not { Button: TaskbarButton.Left, Slot.Kind: TaskbarSlotKind.Tray } start ||
				!Win32NativeApi.GetCursorPos(out var point)) return;
			if (!dragging)
			{
				if (!TaskbarItemLayout.IsSignificantMovement((point.X - start.Point.X) / bar.RenderScale,
					Math.Abs(point.Y - start.Point.Y) / bar.RenderScale)) return;
				dragging = true;
				layout.BeginBarTrayDrag(start.Slot.Key);
			}
			e.Handled = true;
			layout.UpdateBarTrayDrag(bar, start.Slot.Key, point);
		};
		menu.PreviewMouseUp += (_, e) =>
		{
			if (pressed is not { } start || e.ChangedButton != (start.Button == TaskbarButton.Left ? MouseButton.Left : MouseButton.Right)) return;
			e.Handled = true;
			bool wasDragging = dragging;
			pressed = null;
			menu.ReleaseMouseCapture();
			bool valid = Win32NativeApi.GetCursorPos(out var point);
			if (wasDragging)
			{
				dragging = false;
				layout.FinishBarTrayDrag(bar, start.Slot.Key, point, !valid);
				return;
			}
			if (!valid) return;
			// Defer both messages until release: drag and cancelled captures never activate the app.
			bool right = e.ChangedButton == MouseButton.Right;
			if (start.Slot.Kind == TaskbarSlotKind.TrayMore)
			{
				if (menu.TrayMoreBounds is not { } more || !more.Contains(point.X, point.Y)) return;
				InvokeMenuBarTray(start.Slot, more, right, flyouts);
			}
			else if (HitTrayIcon(menu.TrayIconPlacements, point) is { } current && current.Id == start.Slot.Key)
			{
				InvokeMenuBarTray(start.Slot, current.Bounds, right, flyouts);
			}
		};
		menu.LostMouseCapture += (_, _) =>
		{
			if (dragging && pressed is { } start)
				layout.FinishBarTrayDrag(bar, start.Slot.Key, default, true);
			pressed = null;
			dragging = false;
		};
		menu.IsVisibleChanged += (_, _) =>
		{
			if (menu.IsVisible) return;
			if (pressed != null) menu.ReleaseMouseCapture();
			flyouts.CloseTrayFlyout();
		};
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
		PixelPoint cursor = default;
		if (bar == _taskbarOverlays.PrimaryContext && _taskbarOverlays.MacMenuBar is { } menu)
		{
			if (menu.IsMouseCaptured && Win32NativeApi.GetAsyncKeyState(27) < 0) menu.ReleaseMouseCapture();
			if (!menuOrFlyoutOpen && menu.IsVisible && menu.IsMouseOver && !menu.IsMouseCaptured && !bar.IsFullscreen()
				&& Win32NativeApi.GetCursorPos(out cursor) && HitTrayIcon(menu.TrayIconPlacements, cursor) is { } hit
				&& _taskbarScenes.PrimaryScene is { } primary)
			{
				iconId = hit.Id;
				iconBounds = hit.Bounds;
				for (int i = 0; i < primary.Tray.Count; i++)
					if (primary.Tray[i].Id == iconId) { processId = primary.Tray[i].ProcessId; break; }
			}
		}
		else if (!menuOrFlyoutOpen && bar.IsVisibleOrRevealing() && slotIndex >= 0
      && _taskbarScenes.GetScene(bar) is { } scene)
		{
			TaskbarSlot slot = bar.GetSlot(slotIndex);
			if (slot.Kind == TaskbarSlotKind.Tray && slot.Index >= 0 && slot.Index < scene.Tray.Count)
			{
				TrayIconState tray = scene.Tray[slot.Index];
				iconId = tray.Id;
				processId = tray.ProcessId;
				iconBounds = bar.GetSlotBounds(slotIndex);
				Win32NativeApi.GetCursorPos(out cursor);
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
    TaskbarShellHost? shellHost = _taskbarOverlays.ShellHost;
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
