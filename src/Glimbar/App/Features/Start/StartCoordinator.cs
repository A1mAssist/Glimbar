using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Configuration;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Start;

internal sealed class StartCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _postToMainThread;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly TaskbarInputCoordinator _taskbarInput;
  private readonly TaskbarLayoutCoordinator _taskbarLayout;
  private readonly SettingsCoordinator _settingsCoordinator;
  private readonly NotificationCoordinator _notifications;
  private readonly StartMenuService _startMenu;
  private readonly MessageDialogService _dialogs;
  private readonly ApplicationPickerService _applicationPicker;
  private readonly IReadOnlyList<IslandWindow> _windows;
	private readonly PinnedAppLauncher _pinnedAppLauncher = new PinnedAppLauncher();
	private StartLaunch? _pendingStartLaunch;
	private nint _lastStartForegroundWindow;
	private bool _lastStartForegroundWasTaskbar;
	private volatile bool _startMenuClickTrackingEnabled;
	private long _startMenuClickTick = -1L;

	internal StartCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> postToMainThread,
    TaskbarOverlayCoordinator taskbarOverlays,
    TaskbarInputCoordinator taskbarInput,
    TaskbarLayoutCoordinator taskbarLayout,
    SettingsCoordinator settingsCoordinator,
    NotificationCoordinator notifications,
    StartMenuService startMenu,
    MessageDialogService dialogs,
    ApplicationPickerService applicationPicker,
    IReadOnlyList<IslandWindow> windows)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_postToMainThread = postToMainThread;
    _taskbarOverlays = taskbarOverlays;
    _taskbarInput = taskbarInput;
    _taskbarLayout = taskbarLayout;
    _settingsCoordinator = settingsCoordinator;
    _notifications = notifications;
    _startMenu = startMenu;
    _dialogs = dialogs;
    _applicationPicker = applicationPicker;
		_windows = windows;
	}

  private static bool IsWindowUnderCursor(nint window)
  {
    if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
      return Win32NativeApi.MonitorFromPoint(cursorPosition, 2u) == window;
    return false;
  }

  private IReadOnlyList<TaskWindow> TaskbarWindows() =>
    _taskbarOverlays.ShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>();

	internal PinnedAppLauncher PinnedAppLauncher => _pinnedAppLauncher;

	internal StartLaunch? PendingLaunch
	{
		get => _pendingStartLaunch;
		set => _pendingStartLaunch = value;
	}

	internal bool StartMenuClickTrackingEnabled
	{
		get => _startMenuClickTrackingEnabled;
		set => _startMenuClickTrackingEnabled = value;
	}

	internal void ToggleLaunchpad()
	{
		var settings = _settingsStore.Current;
		if (!settings.LaunchpadEnabled)
			return;
		UiDispatcher.Post(() => _startMenu.ToggleLaunchpad(settings,
			path => _postToMainThread(() => TaskbarShellHost.StartApp(path)),
			items => _postToMainThread(() => _settingsCoordinator.QueueSettingsEdit(current => current with { LaunchpadItems = items }))));
	}

	internal void OpenStartMenu()
	{
    nint monitor = _taskbarInput.GetTaskbarWindowHandle();
		StartMenuOpenRoute route = StartMenuController.PlanStartMenuOpen(
			_settingsStore.Current.OwnStart,
      _taskbarOverlays.PrimaryOverlay != null,
      _taskbarOverlays.SecondaryOverlays.Count,
			monitor,
			StartMenuController.WindowsBuild);
		if (route == StartMenuOpenRoute.GlimbarOverlay)
		{
      ShowStartMenuOverlay(_taskbarOverlays.ActiveOverlay, OpenTiming.CaptureNow().Asked);
			return;
		}

    nint foreground = _taskbarOverlays.ActiveOverlay?.ForegroundBeforePress ?? 0;
		bool wasOpen = TaskbarActivator.IsTaskbarProcess(foreground);
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: Start clicked, front at press={TaskbarActivator.GetProcessName(foreground)} 0x{foreground:X} -> {(wasOpen ? "closed" : "opening")}");
		}
		if (wasOpen)
			return;

		if (route == StartMenuOpenRoute.Windows10Fallback)
		{
			StartMenuController.OpenWindows10Fallback(
				_settingsStore.Current.OwnStart,
				key => KeyboardInputSender.TrySendChord(key),
				AppLogger.Log);
			return;
		}
		if (route == StartMenuOpenRoute.WindowsKeyFallback)
		{
			KeyboardInputSender.TrySendChord(91);
			return;
		}

    var known = TaskbarWindows().Select(window => window.Handle).ToHashSet();
		var launch = new StartLaunch(monitor, known, foreground, _uptimeStopwatch.Elapsed.TotalSeconds);
		_pendingStartLaunch = launch;
		Task.Run(() =>
		{
			if (!StartMenuController.TryShowStartMenuOnMonitor(monitor))
			{
				Interlocked.CompareExchange(ref _pendingStartLaunch, null, launch);
				KeyboardInputSender.TrySendChord(91);
			}
		});
	}

	internal void TrackStartLaunch(double nowSeconds)
	{
		if (_pendingStartLaunch is not { } pending)
			return;

		nint foreground = Win32NativeApi.GetForegroundWindow();
		if (foreground != _lastStartForegroundWindow)
		{
			_lastStartForegroundWindow = foreground;
			_lastStartForegroundWasTaskbar = TaskbarActivator.IsTaskbarProcess(foreground);
		}

    var launch = pending.ObserveForeground(nowSeconds, _lastStartForegroundWasTaskbar, IsWindowUnderCursor);
		if (!ReferenceEquals(pending, launch))
			_pendingStartLaunch = launch;
		if (launch is null || !launch.Shown)
			return;
		if (launch.HasExpired(nowSeconds))
		{
			_pendingStartLaunch = null;
			return;
		}

    var windows = TaskbarWindows();
    var target = launch.SelectWindow(windows, foreground, nowSeconds, _taskbarOverlays.ProgressMode != 0, IsWindowUnderCursor);
		if (target is null)
			return;

		_pendingStartLaunch = null;
		if (AltTabWindowOrderQuery.EnsureWindowOnMonitor(target.Handle, launch.Monitor))
		{
			string action = launch.Known.Contains(target.Handle) ? "came forward" : "opened";
			AppLogger.Log($"Taskbar: {target.AppKey} {action} from Start on another screen; moved to Start's screen");
		}
	}

  internal bool CanShowStartMenuOverlay() => _settingsStore.Current.OwnStart && _taskbarOverlays.PrimaryOverlay != null;

	internal bool TryShowStartMenuFromTaskbarClick()
	{
    if (!_startMenuClickTrackingEnabled || _taskbarOverlays.PrimaryOverlay == null)
		{
			return false;
		}
		Interlocked.Exchange(ref _startMenuClickTick, Environment.TickCount64);
    if (!_taskbarInput.NumberKeyWindowHooked)
		{
			_postToMainThread(() => TryOpenStartMenuWithinTimeout());
		}
		return true;
	}

	internal bool TryOpenStartMenuWithinTimeout()
	{
		long clickTick = Interlocked.Exchange(ref _startMenuClickTick, -1L);
		if (clickTick < 0)
			return false;
    if (!TaskbarInputCoordinator.IsTaskbarInputTimely(clickTick, Environment.TickCount64))
		{
			AppLogger.Log($"Start: the Windows key waited {Environment.TickCount64 - clickTick} ms for Glimbar and was let go");
			return false;
		}
		ShowStartMenuOverlay(null, clickTick);
		return true;
	}

	private void ShowStartMenuOverlay(TaskbarOverlayController? overlay, long clickTickCount)
	{
    overlay ??= _taskbarOverlays.PrimaryOverlay;
		if (overlay == null)
			return;

		var menu = overlay == _taskbarOverlays.PrimaryOverlay && _taskbarOverlays.MacMenuBar is { IsVisible: true } top ? top : null;
		var button = menu?.StartBounds ?? overlay.FindSlotBounds(TaskbarSlotKind.Start) ?? overlay.StripScreenBounds;
		var screen = overlay.MonitorBounds;
		var bar = overlay.StripScreenBounds;
		var anchor = new StartAnchor(button.Left, button.Right, bar.Top, screen.Left, screen.Right, screen.Top)
		{
			Edge = menu?.StartBounds != null ? IslandSide.Top : overlay.IslandSide,
			MenuBottom = menu?.TrayHostBounds.Bottom,
			ButtonTop = button.Top,
			BarLeft = bar.Left,
			BarRight = bar.Right,
			ScreenBottom = screen.Bottom
		};
		var actions = CreateStartMenuActions();
		var settings = _settingsStore.Current;
		var timing = new OpenTiming(clickTickCount, Environment.TickCount64);
    UiDispatcher.Post(() => _startMenu.Toggle(settings, anchor, actions, timing));
	}

	private StartActions CreateStartMenuActions()
	{
		void Launch(string path) => _postToMainThread(() => TaskbarShellHost.StartApp(path));

		return new StartActions(
			launch: Launch,
			launchAsAdmin: path => _postToMainThread(() => TaskbarShellHost.StartAppAsAdministrator(path)),
      pinToTaskbar: (path, name) => _postToMainThread(() => _taskbarLayout.MutateTaskbarPins(pins => PinFromStart(pins, path, name))),
      savePins: pins => _postToMainThread(() => _settingsCoordinator.QueueSettingsEdit(settings => settings with { StartPins = pins })),
			power: action => _postToMainThread(() => ExecuteStartPowerAction(action)),
			openFileLocation: ShellFileReveal.OpenFileLocation,
      uninstall: target => _dialogs.ConfirmStoreAppUninstall(_settingsStore.Current, target, () => Launch("ms-settings:appsfeatures")))
		;
	}

	internal static IReadOnlyList<TaskbarPin> PinFromStart(IReadOnlyList<TaskbarPin> pins, string path, string name)
	{
		if (pins.Any(pin => string.Equals(pin.Path, path, StringComparison.OrdinalIgnoreCase)))
			return pins;

		return Array.AsReadOnly<TaskbarPin>([.. pins, new TaskbarPin(path, name)]);
	}

	private static void ExecuteStartPowerAction(StartPower action)
	{
		switch (action)
		{
			case StartPower.Lock:
				PowerActionService.LockSession();
				break;
			case StartPower.SignOut:
				PowerActionService.SignOut();
				break;
			case StartPower.Sleep:
				PowerActionService.Sleep();
				break;
			case StartPower.Restart:
				PowerActionService.Restart();
				break;
			case StartPower.ShutDown:
				PowerActionService.ShutDown();
				break;
		}
	}

	internal void LaunchPinnedApp(int index)
	{
		LaunchSlot slot = ((index < _pinnedAppLauncher.Slots.Count) ? _pinnedAppLauncher.Slots[index] : LaunchSlot.Empty);
		if (slot.IsEmpty)
		{
			AppLogger.Log($"Hotkey: launcher slot {index + 1} is empty");
		}
		else if (!PinnedAppLauncher.TryLaunch(slot))
		{
      _notifications.Show(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
		}
	}

	internal void SetPinnedAppSlot(int index)
	{
		LaunchSlot slot = ((index < _pinnedAppLauncher.Slots.Count) ? _pinnedAppLauncher.Slots[index] : LaunchSlot.Empty);
		if (!slot.IsEmpty)
		{
      foreach (IslandWindow window in _windows)
			{
				window.CloseUntilPointerLeaves();
			}
			if (!PinnedAppLauncher.TryLaunch(slot))
			{
        _notifications.Show(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
			}
			return;
		}
    foreach (IslandWindow window in _windows)
		{
			window.CloseUntilPointerLeaves();
		}
    _applicationPicker.ShowAppSlotPicker(_settingsStore.Current, GlimbarLocalization.TranslateFormat("Slot {0}", index + 1), (string selectedPath) =>
		{
      _settingsCoordinator.QueueSettingsEdit((AppSettings appSettings) =>
			{
				string[] launchApps = new string[6];
				for (int slotIndex = 0; slotIndex < launchApps.Length; slotIndex++)
				{
					launchApps[slotIndex] = ((slotIndex < appSettings.LaunchApps.Count) ? appSettings.LaunchApps[slotIndex] : "");
				}
				launchApps[index] = selectedPath;
				return appSettings with { LaunchApps = launchApps };
			});
		});
	}
}
