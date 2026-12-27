using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Focus;
using Glimbar.App.Runtime;
using Glimbar.Configuration;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Taskbar context menus, their open state and the app actions they invoke.
internal sealed class TaskbarMenuCoordinator
{
	private const int TaskbarAppOpen = 1, TaskbarAppTogglePin = 2, TaskbarAppClose = 3;
	private const int TaskbarAppEndTask = 6, TaskbarAppRunAsAdmin = 7, TaskbarAppReveal = 8;

	private const int StartMenuInstalledApps = 1, StartMenuMobilityCentre = 2, StartMenuPowerOptions = 3;
	private const int StartMenuEventViewer = 4, StartMenuSystem = 5, StartMenuDeviceManager = 6;
	private const int StartMenuNetworkConnections = 7, StartMenuDiskManagement = 8, StartMenuComputerManagement = 9;
	private const int StartMenuTerminal = 10, StartMenuAdminTerminal = 11, StartMenuTaskManager = 12;
	private const int StartMenuWindowsSettings = 13, StartMenuFileExplorer = 14, StartMenuSearch = 15;
	private const int StartMenuRun = 16, StartMenuPower = 17, StartMenuDesktop = 18;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly TrayMenuService _trayMenu;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly FocusTimerCoordinator _focus;
	private readonly Action<Action> _postToMainThread;
	private ExpectedWindowCoordinator _expectedWindows = null!;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;
	private bool _taskbarMenuOpen;

	internal TaskbarMenuCoordinator(
		RuntimeSettingsStore settingsStore,
		TrayMenuService trayMenu,
		TaskbarOverlayCoordinator taskbarOverlays,
		TaskbarLayoutCoordinator taskbarLayout,
		SettingsCoordinator settingsCoordinator,
		FocusTimerCoordinator focus,
		Action<Action> postToMainThread)
	{
		_settingsStore = settingsStore;
		_trayMenu = trayMenu;
		_taskbarOverlays = taskbarOverlays;
		_taskbarLayout = taskbarLayout;
		_settingsCoordinator = settingsCoordinator;
		_focus = focus;
		_postToMainThread = postToMainThread;
	}

	internal void AttachCollaborators(ExpectedWindowCoordinator expectedWindows, TaskbarPreviewCoordinator taskbarPreviews)
	{
		_expectedWindows = expectedWindows;
		_taskbarPreviews = taskbarPreviews;
	}

	internal bool IsOpen => _taskbarMenuOpen || _taskbarOverlays.Cards?.DesktopMenuOpen == true;

	private TaskbarShellHost? ShellHost => _taskbarOverlays.ShellHost;
	private TaskbarOverlayController? ActiveTaskbarOverlay => _taskbarOverlays.ActiveOverlay;
	private nint GetTaskbarWindowHandle() => ActiveTaskbarOverlay?.GetMonitorHandle() ?? 0;

	internal void HandleTaskbarSlotContextMenu(TaskbarScene scene, TaskbarSlot slot, SKPointI clickPoint)
	{
		var app = slot.Kind == TaskbarSlotKind.App && slot.Index < scene.Apps.Count ? scene.Apps[slot.Index] : null;
		string? previewKey = app != null && ActiveTaskbarOverlay is { } bar ? TaskbarPreviewCoordinator.BuildPreviewKey(bar, app.AppKey) : null;
		_taskbarPreviews.ResetTaskbarHover(previewKey);

		if (slot.Kind == TaskbarSlotKind.Start)
		{
			ShowWindowsTaskbarStartMenu(clickPoint);
			return;
		}
		if (app != null)
		{
			ShowTaskbarAppMenu(app, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
			return;
		}
		bool menuBar = _taskbarOverlays.MacMenuBar is { IsVisible: true } top && top.TrayHostBounds.Contains(clickPoint.X, clickPoint.Y);
		if (slot.Kind == TaskbarSlotKind.Clock)
		{
			const int showSeconds = 1, dateTime = 2, taskManagerInClockMenu = 4, taskbarSettingsInClockMenu = 5;
			ShowTaskbarPopupMenu([
				new TrayMenuItem(showSeconds, GlimbarLocalization.Translate("Show seconds"), _settingsStore.Current.TaskbarClockSeconds),
				TrayMenuItem.Separator,
				new TrayMenuItem(dateTime, GlimbarLocalization.Translate("Adjust date and time")),
				new TrayMenuItem(taskManagerInClockMenu, GlimbarLocalization.Translate("Task Manager")),
				new TrayMenuItem(taskbarSettingsInClockMenu, GlimbarLocalization.Translate(menuBar ? "Menu bar settings…" : "Taskbar settings…"))
			], command =>
			{
				if (command == showSeconds)
				{
					_settingsCoordinator.QueueSettingsEdit(settings => settings with { TaskbarClockSeconds = !settings.TaskbarClockSeconds });
				}
				else if (command == dateTime)
				{
					TaskbarShellHost.StartApp("ms-settings:dateandtime");
				}
				else if (command == taskManagerInClockMenu)
				{
					TaskbarShellHost.StartApp("taskmgr.exe");
				}
				else if (command == taskbarSettingsInClockMenu)
				{
					if (menuBar) _settingsCoordinator.OpenSettingsSection("MenuBarClock", "");
					else _settingsCoordinator.OpenSettingsSection("Taskbar", "Glimbar taskbar");
				}
			}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
			return;
		}
		if (slot.Kind == TaskbarSlotKind.Extra && slot.Index != 0)
		{
			const int toggleTimer = 1, resetTimer = 2, hideTimer = 3;
			ShowTaskbarPopupMenu([
				new TrayMenuItem(toggleTimer, GlimbarLocalization.Translate(_focus.IsPaused ? "Resume timer" : "Pause timer")),
				new TrayMenuItem(resetTimer, GlimbarLocalization.Translate("Reset timer")),
				TrayMenuItem.Separator,
				new TrayMenuItem(hideTimer, GlimbarLocalization.Translate("Hide focus timer"))
			], command =>
			{
				if (command == toggleTimer)
					_focus.Toggle();
				else if (command == resetTimer)
					_focus.Reset();
				else if (command == hideTimer)
					_settingsCoordinator.QueueSettingsEdit(settings => settings with { TaskbarFocusTimer = false });
			}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
			return;
		}

		const int taskManager = 4, taskbarSettings = 5;
		List<TrayMenuItem> items = [];
		Action<int>? mute = null;
		if (slot.Kind == TaskbarSlotKind.Bell && _settingsStore.Current.NotificationMuteMenu && _taskbarOverlays.Cards is { } cards)
		{
			nint foreground = ActiveTaskbarOverlay?.ForegroundBeforePress ?? 0;
			if (foreground == 0) foreground = TaskbarActivator.GetForeignForegroundWindow();
			if (foreground == 0) foreground = ActiveTaskbarOverlay?.LastPolledForegroundWindow ?? 0;
			(items, mute) = cards.Notifications.MuteMenu(foreground);
			items.Add(TrayMenuItem.Separator);
		}
		items.Add(new TrayMenuItem(taskManager, GlimbarLocalization.Translate("Task Manager")));
		items.Add(new TrayMenuItem(taskbarSettings, GlimbarLocalization.Translate(menuBar ? "Menu bar settings…" : "Taskbar settings…")));
		ShowTaskbarPopupMenu(items, command =>
		{
			if (command == taskManager)
				TaskbarShellHost.StartApp("taskmgr.exe");
			else if (command == taskbarSettings)
			{
				if (menuBar) _settingsCoordinator.OpenSettingsSection("MenuBar", "");
				else _settingsCoordinator.OpenSettingsSection("Taskbar", "Glimbar taskbar");
			}
			else mute?.Invoke(command);
		}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
	}

	internal void ShowTaskbarAppMenu(TaskbarApp app)
	{
		PixelPoint anchorPoint = Win32NativeApi.GetCursorPos(out var cursor) ? cursor : default;
		ShowTaskbarAppMenu(app, anchorPoint);
	}

	internal static List<TrayMenuItem> BuildTaskbarAppMenuItems(TaskbarApp app, string? path, bool allowPin = true)
	{
		var items = new List<TrayMenuItem>();
		if (path != null)
		{
			items.Add(new TrayMenuItem(TaskbarAppOpen, GlimbarLocalization.Translate(app.IsRunning ? "New window" : "Open"),
				icon: app.IsRunning ? GlimbarIcon.AppWindow : GlimbarIcon.ExternalLink));
			if (LaunchTargetClassifier.CanRunAsAdministrator(path))
				items.Add(new TrayMenuItem(TaskbarAppRunAsAdmin, GlimbarLocalization.Translate("Run as administrator"), icon: GlimbarIcon.ShieldCheck));
			if (AppTargetResolver.IsResolvableTarget(path))
				items.Add(new TrayMenuItem(TaskbarAppReveal, GlimbarLocalization.Translate("Open file location"), icon: GlimbarIcon.Folder));
		}
		if (allowPin)
			items.Add(new TrayMenuItem(TaskbarAppTogglePin, GlimbarLocalization.Translate(app.IsPinned ? "Unpin from taskbar" : "Pin to taskbar"),
				enabled: app.IsPinned || path != null, icon: app.IsPinned ? GlimbarIcon.Unpin : GlimbarIcon.Pin));
		if (app.IsRunning)
		{
			if (items.Count > 0) items.Add(TrayMenuItem.Separator);
			items.Add(new TrayMenuItem(TaskbarAppClose, GlimbarLocalization.Translate(app.Windows.Count > 1 ? "Close all windows" : "Close window"),
				icon: GlimbarIcon.CloseLarge));
			items.Add(new TrayMenuItem(TaskbarAppEndTask, GlimbarLocalization.Translate("End task"), icon: GlimbarIcon.Square));
		}
		return items;
	}

	private void ShowTaskbarAppMenu(TaskbarApp app, PixelPoint anchorPoint)
	{
		string? path = app.LaunchPath ?? ShellHost?.ShellState.Running.GetValueOrDefault(app.AppKey)?.LaunchPath;
		var items = BuildTaskbarAppMenuItems(app, path, allowPin: Settings.CustomTaskbar);
		if (items.Count == 0) return;
		nint monitor = GetTaskbarWindowHandle();
		ShowTaskbarPopupMenu(items, command =>
		{
			switch (command)
			{
				case TaskbarAppOpen when path != null:
					TaskbarShellHost.StartAppFromTaskbar(path, monitor);
					_expectedWindows.Track(app.AppKey, monitor);
					break;
				case TaskbarAppRunAsAdmin when path != null:
					TaskbarShellHost.StartAppAsAdministrator(path);
					_expectedWindows.Track(app.AppKey, monitor);
					break;
				case TaskbarAppReveal when path != null:
					ShellFileReveal.OpenFileLocation(path, app.Name);
					break;
				case TaskbarAppTogglePin:
					PinOrUnpinTaskbarApp(app, path);
					break;
				case TaskbarAppEndTask:
					ProcessTerminator.EndTasksForWindows(app.Windows.Select(window => window.Handle));
					break;
				case TaskbarAppClose:
					foreach (var window in app.Windows)
						ShellHost?.CloseTaskWindow(window.Handle);
					break;
			}
		}, anchorPoint);
	}

	internal bool TryActivateHiddenTaskbarApp(TaskbarApp app)
	{
		nint monitor = GetTaskbarWindowHandle();
		if (app.Windows.Count > 0 || _taskbarOverlays.SecondaryOverlays.Count == 0 || monitor == 0 || _taskbarOverlays.ProgressMode == 0)
			return false;

		var window = SelectHiddenTaskbarWindow(GetTaskbarWindowsForApp(app.AppKey));
		if (window == null)
			return false;
		if (TaskbarActivator.IsMinimized(window.Handle))
			TaskbarActivator.ActivateWindow(window.Handle);
		AltTabWindowOrderQuery.EnsureWindowOnMonitor(window.Handle, monitor);
		TaskbarActivator.ActivateWindow(window.Handle);
		AppLogger.Log($"Taskbar: {app.Name} was open on another screen; brought to the screen its bar is on");
		return true;
	}

	internal List<TaskWindow> GetTaskbarWindowsForApp(string appKey) =>
		(ShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>())
			.Where(window => ResolveWindowProcessName(window) == appKey).ToList();

	internal static TaskWindow? SelectHiddenTaskbarWindow(IReadOnlyList<TaskWindow> windows) =>
		windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();

	internal string ResolveWindowProcessName(TaskWindow window)
	{
		var aliases = _taskbarLayout.GetStartMenuLaunchMap(_taskbarLayout.GetBarPins(), ShellHost?.ShellState);
		return TrayAppResolver.NormalizeAppKey(aliases.TryGetValue(window.AppKey, out var alias) ? alias : window.AppKey);
	}

	internal static IReadOnlyList<TrayMenuItem> BuildWindowsTaskbarStartMenuItems() =>
	[
		new(StartMenuInstalledApps, GlimbarLocalization.Translate("Installed apps")),
		new(StartMenuMobilityCentre, GlimbarLocalization.Translate("Mobility Center")),
		new(StartMenuPowerOptions, GlimbarLocalization.Translate("Power Options")),
		new(StartMenuEventViewer, GlimbarLocalization.Translate("Event Viewer")),
		new(StartMenuSystem, GlimbarLocalization.Translate("System")),
		new(StartMenuDeviceManager, GlimbarLocalization.Translate("Device Manager")),
		new(StartMenuNetworkConnections, GlimbarLocalization.Translate("Network Connections")),
		new(StartMenuDiskManagement, GlimbarLocalization.Translate("Disk Management")),
		new(StartMenuComputerManagement, GlimbarLocalization.Translate("Computer Management")),
		TrayMenuItem.Separator,
		new(StartMenuTerminal, GlimbarLocalization.Translate("Terminal")),
		new(StartMenuAdminTerminal, GlimbarLocalization.Translate("Terminal (Admin)")),
		new(StartMenuTaskManager, GlimbarLocalization.Translate("Task Manager")),
		new(StartMenuWindowsSettings, GlimbarLocalization.Translate("Windows Settings")),
		new(StartMenuFileExplorer, GlimbarLocalization.Translate("File Explorer")),
		new(StartMenuSearch, GlimbarLocalization.Translate("Search")),
		new(StartMenuRun, GlimbarLocalization.Translate("Run")),
		new(StartMenuPower, GlimbarLocalization.Translate("Shut down or sign out")),
		new(StartMenuDesktop, GlimbarLocalization.Translate("Show desktop"))
	];

	private void ShowWindowsTaskbarStartMenu(SKPointI clickPoint)
	{
		PixelPoint anchor = new() { X = clickPoint.X, Y = clickPoint.Y };
		SetTaskbarMenuOpen(true);
		var items = BuildWindowsTaskbarStartMenuItems();
		void ExecuteCommand(int command, PixelRect? selectedRow) => _postToMainThread(() =>
		{
			if (command == StartMenuPower && selectedRow is { } row)
			{
				ShowWindowsPowerMenu(row.Width > 0 && row.Height > 0 ? row : new PixelRect(anchor.X, anchor.Y, 1, 1));
				return;
			}

			SetTaskbarMenuOpen(false);
			switch (command)
			{
				case StartMenuInstalledApps: TaskbarShellHost.StartApp("ms-settings:appsfeatures"); break;
				case StartMenuMobilityCentre: TaskbarShellHost.StartApp("mblctr.exe"); break;
				case StartMenuPowerOptions: TaskbarShellHost.StartApp("powercfg.cpl"); break;
				case StartMenuEventViewer: TaskbarShellHost.StartApp("eventvwr.msc"); break;
				case StartMenuSystem: TaskbarShellHost.StartApp("ms-settings:system"); break;
				case StartMenuDeviceManager: TaskbarShellHost.StartApp("devmgmt.msc"); break;
				case StartMenuNetworkConnections: TaskbarShellHost.StartApp("ncpa.cpl"); break;
				case StartMenuDiskManagement: TaskbarShellHost.StartApp("diskmgmt.msc"); break;
				case StartMenuComputerManagement: TaskbarShellHost.StartApp("compmgmt.msc"); break;
				case StartMenuTerminal: TaskbarShellHost.StartApp("wt.exe"); break;
				case StartMenuAdminTerminal: TaskbarShellHost.StartAppAsAdministrator("wt.exe"); break;
				case StartMenuTaskManager: TaskbarShellHost.StartApp("taskmgr.exe"); break;
				case StartMenuWindowsSettings: TaskbarShellHost.StartApp("ms-settings:"); break;
				case StartMenuFileExplorer: TaskbarShellHost.StartApp("explorer.exe"); break;
				case StartMenuSearch: KeyboardInputSender.TrySendChord(91, 83); break;
				case StartMenuRun: KeyboardInputSender.TrySendChord(91, 82); break;
				case StartMenuDesktop: TaskbarDesktopMinimizer.ToggleDesktop(); break;
			}
		});
		var clearOf = MenuExclusion(anchor);
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(Settings, items,
			command => ExecuteCommand(command, null), clearOf: clearOf, anchorPoint: anchor,
			onCommandAtItem: (command, row) => ExecuteCommand(command, row),
			dismissed: () => _postToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private AppSettings Settings => _settingsStore.Current;

	private void ShowWindowsPowerMenu(PixelRect opener)
	{
		const int lockSession = 1, signOut = 2, sleep = 3, restart = 4, shutDown = 5;
		SetTaskbarMenuOpen(true);
		var items = new List<TrayMenuItem>
		{
			new(lockSession, GlimbarLocalization.Translate("Lock")),
			new(signOut, GlimbarLocalization.Translate("Sign out")),
			TrayMenuItem.Separator,
			new(sleep, GlimbarLocalization.Translate("Sleep")),
			new(restart, GlimbarLocalization.Translate("Restart")),
			new(shutDown, GlimbarLocalization.Translate("Shut down"))
		};
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(Settings, items, command =>
		{
			_postToMainThread(() =>
			{
				SetTaskbarMenuOpen(false);
				switch (command)
				{
					case lockSession: PowerActionService.LockSession(); break;
					case signOut: PowerActionService.SignOut(); break;
					case sleep: PowerActionService.Sleep(); break;
					case restart: PowerActionService.Restart(); break;
					case shutDown: PowerActionService.ShutDown(); break;
				}
			});
		}, submenuOf: opener, dismissed: () => _postToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	internal (int Left, int Top, int Right, int Bottom)? MenuExclusion(PixelPoint anchor, bool includeDock = true)
	{
		if (_taskbarOverlays.MacMenuBar is { IsVisible: true, TrayHostBounds: var top } && top.Contains(anchor.X, anchor.Y))
			return (top.Left, top.Top, top.Right, top.Bottom);
		return includeDock && ActiveTaskbarOverlay?.StripScreenBounds is { } dock
			? (dock.Left, dock.Top, dock.Right, dock.Bottom) : null;
	}

	internal void ShowTaskbarPopupMenu(List<TrayMenuItem> items, Action<int> onSelected, PixelPoint anchorPoint)
	{
		var settings = _settingsStore.Current;
		SetTaskbarMenuOpen(true);
		var clearOf = MenuExclusion(anchorPoint);
		UiDispatcher.Post(() => _trayMenu.ShowTrayMenu(settings, items,
			command => _postToMainThread(() => { SetTaskbarMenuOpen(false); onSelected(command); }),
			clearOf: clearOf, anchorPoint: anchorPoint,
			dismissed: () => _postToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	internal void SetTaskbarMenuOpen(bool open)
	{
		_taskbarMenuOpen = open;
		foreach (var bar in _taskbarLayout.GetTaskbarOverlays())
			bar.NeedsRedraw = true;
	}

	internal void PinOrUnpinTaskbarApp(TaskbarApp app, string? launch)
	{
		if (app.IsPinned)
		{
			var paths = (_taskbarLayout.CachedPins?.Pins ?? Array.Empty<PinnedApp>())
				.Where(pin => pin.AppKey == app.AppKey)
				.Select(pin => pin.LaunchPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
			_taskbarLayout.MutateTaskbarPins(pins => pins.Where(pin => !paths.Contains(pin.Path)).ToList().AsReadOnly());
			return;
		}
		if (launch == null)
			return;

		string name = launch.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
			&& ShellItemResolver.GetDisplayName(launch) is { Length: > 0 } displayName ? displayName : app.Name;
		string appKey = app.AppKey;
		_taskbarLayout.MutateTaskbarPins(pins => Array.AsReadOnly<TaskbarPin>([.. pins, new TaskbarPin(launch, name, appKey)]));
	}
}
