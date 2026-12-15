using System;
using System.Collections.Generic;
using System.Linq;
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

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleTaskbarSlotContextMenu(TaskbarScene scene, TaskbarSlot slot, SKPointI clickPoint)
	{
		var app = slot.Kind == TaskbarSlotKind.App && slot.Index < scene.Apps.Count ? scene.Apps[slot.Index] : null;
		string? previewKey = app != null && ActiveTaskbarOverlay is { } bar ? BuildPreviewKey(bar, app.AppKey) : null;
		ResetTaskbarHover(previewKey);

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
		if (slot.Kind == TaskbarSlotKind.Clock)
		{
			const int showSeconds = 1, dateTime = 2, taskManagerInClockMenu = 4, taskbarSettingsInClockMenu = 5;
			ShowTaskbarPopupMenu([
				new TrayMenuItem(showSeconds, GlimbarLocalization.Translate("Show seconds"), _settings.TaskbarClockSeconds),
				TrayMenuItem.Separator,
				new TrayMenuItem(dateTime, GlimbarLocalization.Translate("Adjust date and time")),
				new TrayMenuItem(taskManagerInClockMenu, GlimbarLocalization.Translate("Task Manager")),
				new TrayMenuItem(taskbarSettingsInClockMenu, GlimbarLocalization.Translate("Taskbar settings…"))
			], command =>
			{
				if (command == showSeconds)
				{
					QueueSettingsEdit(settings => settings with { TaskbarClockSeconds = !settings.TaskbarClockSeconds });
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
					OpenSettingsSection("Taskbar", "Glimbar taskbar");
				}
			}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
			return;
		}

		const int taskManager = 4, taskbarSettings = 5;
		ShowTaskbarPopupMenu([
			new TrayMenuItem(taskManager, GlimbarLocalization.Translate("Task Manager")),
			new TrayMenuItem(taskbarSettings, GlimbarLocalization.Translate("Taskbar settings…"))
		], command =>
		{
			if (command == taskManager)
				TaskbarShellHost.StartApp("taskmgr.exe");
			else if (command == taskbarSettings)
				OpenSettingsSection("Taskbar", "Glimbar taskbar");
		}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
	}

	private void ShowTaskbarAppMenu(TaskbarApp app)
	{
		PixelPoint anchorPoint = Win32NativeApi.GetCursorPos(out var cursor) ? cursor : default;
		ShowTaskbarAppMenu(app, anchorPoint);
	}

	private void ShowTaskbarAppMenu(TaskbarApp app, PixelPoint anchorPoint)
	{
		const int open = 1, togglePin = 2, close = 3, endTask = 6, runAsAdmin = 7, reveal = 8;
		string? path = app.LaunchPath ?? _taskbarShellHost?.ShellState.Running.GetValueOrDefault(app.AppKey)?.LaunchPath;
		var items = new List<TrayMenuItem>();
		if (path != null)
		{
			items.Add(new TrayMenuItem(open, GlimbarLocalization.Translate(app.IsRunning ? "New window" : "Open")));
			if (LaunchTargetClassifier.CanRunAsAdministrator(path))
				items.Add(new TrayMenuItem(runAsAdmin, GlimbarLocalization.Translate("Run as administrator")));
			if (AppTargetResolver.IsResolvableTarget(path))
				items.Add(new TrayMenuItem(reveal, GlimbarLocalization.Translate("Open file location")));
		}
		items.Add(new TrayMenuItem(togglePin, GlimbarLocalization.Translate(app.IsPinned ? "Unpin from taskbar" : "Pin to taskbar"),
			enabled: app.IsPinned || path != null));
		if (app.IsRunning)
		{
			items.Add(TrayMenuItem.Separator);
			if (ProcessTerminator.IsTaskbarEndTaskEnabled() || app.Windows.Any(window => _closedTaskbarWindowHandles.Contains(window.Handle)))
				items.Add(new TrayMenuItem(endTask, GlimbarLocalization.Translate("End task")));
			items.Add(new TrayMenuItem(close, GlimbarLocalization.Translate(app.Windows.Count > 1 ? "Close all windows" : "Close window")));
		}

		nint monitor = GetTaskbarWindowHandle();
		ShowTaskbarPopupMenu(items, command =>
		{
			switch (command)
			{
				case open when path != null:
					TaskbarShellHost.StartAppFromTaskbar(path, monitor);
					TrackExpectedTaskbarWindow(app.AppKey, monitor);
					break;
				case runAsAdmin when path != null:
					TaskbarShellHost.StartAppAsAdministrator(path);
					TrackExpectedTaskbarWindow(app.AppKey, monitor);
					break;
				case reveal when path != null:
					ShellFileReveal.OpenFileLocation(path, app.Name);
					break;
				case togglePin:
					PinOrUnpinTaskbarApp(app, path);
					break;
				case endTask:
					ProcessTerminator.EndTasksForWindows(app.Windows.Select(window => window.Handle));
					break;
				case close:
					foreach (var window in app.Windows)
						_taskbarShellHost?.CloseTaskWindow(window.Handle);
					WatchClosedTaskbarApp(app);
					break;
			}
		}, anchorPoint);
	}

	private bool TryActivateHiddenTaskbarApp(TaskbarApp app)
	{
		nint monitor = GetTaskbarWindowHandle();
		if (app.Windows.Count > 0 || _secondaryTaskbarOverlays.Count == 0 || monitor == 0 || _taskbarProgressMode == 0)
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

	private List<TaskWindow> GetTaskbarWindowsForApp(string appKey) =>
		(_taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>())
			.Where(window => ResolveWindowProcessName(window) == appKey).ToList();

	internal static TaskWindow? SelectHiddenTaskbarWindow(IReadOnlyList<TaskWindow> windows) =>
		windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();

	private void TrackExpectedTaskbarWindow(string processName, nint shellWindowHandle)
	{
		if (shellWindowHandle == 0 || _secondaryTaskbarOverlays.Count == 0)
			return;

		var known = (_taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>())
			.Where(window => ResolveWindowProcessName(window) == processName)
			.Select(window => window.Handle).ToHashSet();
		_expectedTaskbarWindows.Add(new ExpectedWindow(processName, shellWindowHandle, known, _uptimeStopwatch.Elapsed.TotalSeconds + 10));
	}

	private string ResolveWindowProcessName(TaskWindow window)
	{
		var aliases = GetStartMenuLaunchMap(GetBarPins(), _taskbarShellHost?.ShellState);
		return TrayAppResolver.NormalizeAppKey(aliases.TryGetValue(window.AppKey, out var alias) ? alias : window.AppKey);
	}

	private void ReconcileExpectedWindows(double nowSeconds)
	{
		if (_expectedTaskbarWindows.Count == 0)
			return;

		var windows = _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>();
		for (int index = _expectedTaskbarWindows.Count - 1; index >= 0; index--)
		{
			var expected = _expectedTaskbarWindows[index];
			var opened = windows.FirstOrDefault(window => ResolveWindowProcessName(window) == expected.AppKey
				&& !expected.Known.Contains(window.Handle));
			if (opened != null && AltTabWindowOrderQuery.EnsureWindowOnMonitor(opened.Handle, expected.Monitor))
			{
				AppLogger.Log($"Taskbar: {expected.AppKey} opened on another screen; moved to the screen it was started from");
			}
			if (opened != null || nowSeconds >= expected.Until)
				_expectedTaskbarWindows.RemoveAt(index);
		}
	}

	private void WatchClosedTaskbarApp(TaskbarApp app)
	{
		var handles = app.Windows.Select(window => window.Handle).ToArray();
		RunAfterDelay(3000, () =>
		{
			var stillOpen = handles.Where(ShellWin32Interop.IsWindow).ToArray();
			if (stillOpen.Length == 0)
				return;

			_closedTaskbarWindowHandles.UnionWith(stillOpen);
			_closedTaskbarWindowHandles.RemoveWhere(handle => !ShellWin32Interop.IsWindow(handle));
			AppLogger.Log($"Taskbar: {app.Name} stayed open after Close window: End task offered in its menu");
			ShowNotification(GlimbarLocalization.TranslateFormat("{0} did not close", app.Name),
				GlimbarLocalization.Translate("Right-click it on the taskbar and choose End task to close it for sure."), null, 0f, NoticeGlyph.None);
		});
	}

	private const int StartMenuInstalledApps = 1, StartMenuMobilityCentre = 2, StartMenuPowerOptions = 3;
	private const int StartMenuEventViewer = 4, StartMenuSystem = 5, StartMenuDeviceManager = 6;
	private const int StartMenuNetworkConnections = 7, StartMenuDiskManagement = 8, StartMenuComputerManagement = 9;
	private const int StartMenuTerminal = 10, StartMenuAdminTerminal = 11, StartMenuTaskManager = 12;
	private const int StartMenuWindowsSettings = 13, StartMenuFileExplorer = 14, StartMenuSearch = 15;
	private const int StartMenuRun = 16, StartMenuPower = 17, StartMenuDesktop = 18;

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
		new(StartMenuDesktop, GlimbarLocalization.Translate("Desktop"))
	];

	private void ShowWindowsTaskbarStartMenu(SKPointI clickPoint)
	{
		PixelPoint anchor = new() { X = clickPoint.X, Y = clickPoint.Y };
		SetTaskbarMenuOpen(true);
		var items = BuildWindowsTaskbarStartMenuItems();
		void ExecuteCommand(int command, PixelRect? selectedRow) => PostToMainThread(() =>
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
				case StartMenuDesktop: KeyboardInputSender.TrySendChord(91, 68); break;
			}
		});
		var clearOf = ActiveTaskbarOverlay?.StripScreenBounds is { } bounds
			? (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom) : ((int Left, int Top, int Right, int Bottom)?)null;
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(_settings, items,
			command => ExecuteCommand(command, null), clearOf: clearOf, anchorPoint: anchor,
			onCommandAtItem: (command, row) => ExecuteCommand(command, row),
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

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
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(_settings, items, command =>
		{
			PostToMainThread(() =>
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
		}, submenuOf: opener, dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private void ShowTaskbarPopupMenu(List<TrayMenuItem> items, Action<int> onSelected, PixelPoint anchorPoint)
	{
		var settings = _settings;
		SetTaskbarMenuOpen(true);
		(int Left, int Top, int Right, int Bottom)? clearOf = ActiveTaskbarOverlay?.StripScreenBounds is { } bounds
			? (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom) : null;
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(settings, items,
			command => PostToMainThread(() => { SetTaskbarMenuOpen(false); onSelected(command); }),
			clearOf: clearOf, anchorPoint: anchorPoint,
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private void SetTaskbarMenuOpen(bool open)
	{
		_taskbarMenuOpen = open;
		foreach (var bar in GetTaskbarOverlays())
			bar.NeedsRedraw = true;
	}

	private void PinOrUnpinTaskbarApp(TaskbarApp app, string? launch)
	{
		if (app.IsPinned)
		{
			var paths = (_barPins?.Pins ?? Array.Empty<PinnedApp>())
				.Where(pin => pin.AppKey == app.AppKey)
				.Select(pin => pin.LaunchPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
			MutateTaskbarPins(pins => pins.Where(pin => !paths.Contains(pin.Path)).ToList().AsReadOnly());
			return;
		}
		if (launch == null)
			return;

		string name = launch.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
			&& ShellItemResolver.GetDisplayName(launch) is { Length: > 0 } displayName ? displayName : app.Name;
		string appKey = app.AppKey;
		MutateTaskbarPins(pins => Array.AsReadOnly<TaskbarPin>([.. pins, new TaskbarPin(launch, name, appKey)]));
	}
}
