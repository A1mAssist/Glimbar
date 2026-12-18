using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
	private readonly Func<AppSettings> _settings;
	private readonly Func<double> _uptimeSeconds;
	private readonly Action<Action> _postToMainThread;
	private readonly Func<TaskbarOverlayController?> _primaryTaskbarOverlay;
	private readonly Func<int> _secondaryTaskbarOverlayCount;
	private readonly Func<nint> _getTaskbarWindowHandle;
	private readonly Func<TaskbarOverlayController?> _activeTaskbarOverlay;
	private readonly Func<IReadOnlyList<TaskWindow>> _taskbarWindows;
	private readonly Func<bool> _taskbarProgressOn;
	private readonly Func<bool> _taskbarNumberKeyWindowHooked;
	private readonly Func<nint, bool> _isWindowUnderCursor;
	private readonly Func<long, long, bool> _isTaskbarInputTimely;
	private readonly Action<AppSettings, StartAnchor, StartActions, OpenTiming> _toggleStartMenu;
	private readonly Action<AppSettings, string, Action> _confirmStoreAppUninstall;
	private readonly Action<Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>>> _mutateTaskbarPins;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Func<IReadOnlyList<IslandWindow>> _windows;
	private readonly Action<string, string, Action?, float, NoticeGlyph> _showNotification;
	private readonly Action<AppSettings, string, Action<string>> _showAppSlotPicker;
	private readonly PinnedAppLauncher _pinnedAppLauncher = new PinnedAppLauncher();
	private StartLaunch? _pendingStartLaunch;
	private nint _lastStartForegroundWindow;
	private bool _lastStartForegroundWasTaskbar;
	private volatile bool _startMenuClickTrackingEnabled;
	private long _startMenuClickTick = -1L;

	internal StartCoordinator(
		Func<AppSettings> settings,
		Func<double> uptimeSeconds,
		Action<Action> postToMainThread,
		Func<TaskbarOverlayController?> primaryTaskbarOverlay,
		Func<int> secondaryTaskbarOverlayCount,
		Func<nint> getTaskbarWindowHandle,
		Func<TaskbarOverlayController?> activeTaskbarOverlay,
		Func<IReadOnlyList<TaskWindow>> taskbarWindows,
		Func<bool> taskbarProgressOn,
		Func<bool> taskbarNumberKeyWindowHooked,
		Func<nint, bool> isWindowUnderCursor,
		Func<long, long, bool> isTaskbarInputTimely,
		Action<AppSettings, StartAnchor, StartActions, OpenTiming> toggleStartMenu,
		Action<AppSettings, string, Action> confirmStoreAppUninstall,
		Action<Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>>> mutateTaskbarPins,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Func<IReadOnlyList<IslandWindow>> windows,
		Action<string, string, Action?, float, NoticeGlyph> showNotification,
		Action<AppSettings, string, Action<string>> showAppSlotPicker)
	{
		_settings = settings;
		_uptimeSeconds = uptimeSeconds;
		_postToMainThread = postToMainThread;
		_primaryTaskbarOverlay = primaryTaskbarOverlay;
		_secondaryTaskbarOverlayCount = secondaryTaskbarOverlayCount;
		_getTaskbarWindowHandle = getTaskbarWindowHandle;
		_activeTaskbarOverlay = activeTaskbarOverlay;
		_taskbarWindows = taskbarWindows;
		_taskbarProgressOn = taskbarProgressOn;
		_taskbarNumberKeyWindowHooked = taskbarNumberKeyWindowHooked;
		_isWindowUnderCursor = isWindowUnderCursor;
		_isTaskbarInputTimely = isTaskbarInputTimely;
		_toggleStartMenu = toggleStartMenu;
		_confirmStoreAppUninstall = confirmStoreAppUninstall;
		_mutateTaskbarPins = mutateTaskbarPins;
		_queueSettingsEdit = queueSettingsEdit;
		_windows = windows;
		_showNotification = showNotification;
		_showAppSlotPicker = showAppSlotPicker;
	}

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

	internal void OpenStartMenu()
	{
		nint monitor = _getTaskbarWindowHandle();
		StartMenuOpenRoute route = StartMenuController.PlanStartMenuOpen(
			_settings().OwnStart,
			_primaryTaskbarOverlay() != null,
			_secondaryTaskbarOverlayCount(),
			monitor,
			StartMenuController.WindowsBuild);
		if (route == StartMenuOpenRoute.GlimbarOverlay)
		{
			ShowStartMenuOverlay(_activeTaskbarOverlay(), OpenTiming.CaptureNow().Asked);
			return;
		}

		nint foreground = _activeTaskbarOverlay()?.ForegroundBeforePress ?? 0;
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
				_settings().OwnStart,
				key => KeyboardInputSender.TrySendChord(key),
				AppLogger.Log);
			return;
		}
		if (route == StartMenuOpenRoute.WindowsKeyFallback)
		{
			KeyboardInputSender.TrySendChord(91);
			return;
		}

		var known = _taskbarWindows().Select(window => window.Handle).ToHashSet();
		var launch = new StartLaunch(monitor, known, foreground, _uptimeSeconds());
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

		var launch = pending.ObserveForeground(nowSeconds, _lastStartForegroundWasTaskbar, _isWindowUnderCursor);
		if (!ReferenceEquals(pending, launch))
			_pendingStartLaunch = launch;
		if (launch is null || !launch.Shown)
			return;
		if (launch.HasExpired(nowSeconds))
		{
			_pendingStartLaunch = null;
			return;
		}

		var windows = _taskbarWindows();
		var target = launch.SelectWindow(windows, foreground, nowSeconds, _taskbarProgressOn(), _isWindowUnderCursor);
		if (target is null)
			return;

		_pendingStartLaunch = null;
		if (AltTabWindowOrderQuery.EnsureWindowOnMonitor(target.Handle, launch.Monitor))
		{
			string action = launch.Known.Contains(target.Handle) ? "came forward" : "opened";
			AppLogger.Log($"Taskbar: {target.AppKey} {action} from Start on another screen; moved to Start's screen");
		}
	}

	internal bool CanShowStartMenuOverlay() => _settings().OwnStart && _primaryTaskbarOverlay() != null;

	internal bool TryShowStartMenuFromTaskbarClick()
	{
		if (!_startMenuClickTrackingEnabled || _primaryTaskbarOverlay() == null)
		{
			return false;
		}
		Interlocked.Exchange(ref _startMenuClickTick, Environment.TickCount64);
		if (!_taskbarNumberKeyWindowHooked())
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
		if (!_isTaskbarInputTimely(clickTick, Environment.TickCount64))
		{
			AppLogger.Log($"Start: the Windows key waited {Environment.TickCount64 - clickTick} ms for Glimbar and was let go");
			return false;
		}
		ShowStartMenuOverlay(null, clickTick);
		return true;
	}

	private void ShowStartMenuOverlay(TaskbarOverlayController? overlay, long clickTickCount)
	{
		overlay ??= _primaryTaskbarOverlay();
		if (overlay == null)
			return;

		var button = overlay.FindSlotBounds(TaskbarSlotKind.Start) ?? overlay.StripScreenBounds;
		var screen = overlay.MonitorBounds;
		var bar = overlay.StripScreenBounds;
		var anchor = new StartAnchor(button.Left, button.Right, bar.Top, screen.Left, screen.Right, screen.Top)
		{
			Edge = overlay.IslandSide,
			ButtonTop = button.Top,
			BarLeft = bar.Left,
			BarRight = bar.Right,
			ScreenBottom = screen.Bottom
		};
		var actions = CreateStartMenuActions();
		var settings = _settings();
		var timing = new OpenTiming(clickTickCount, Environment.TickCount64);
		UiDispatcher.Post(() => _toggleStartMenu(settings, anchor, actions, timing));
	}

	private StartActions CreateStartMenuActions()
	{
		void Launch(string path) => _postToMainThread(() => TaskbarShellHost.StartApp(path));

		return new StartActions(
			launch: Launch,
			launchAsAdmin: path => _postToMainThread(() => TaskbarShellHost.StartAppAsAdministrator(path)),
			pinToTaskbar: (path, name) => _postToMainThread(() => _mutateTaskbarPins(pins => PinFromStart(pins, path, name))),
			savePins: pins => _postToMainThread(() => _queueSettingsEdit(settings => settings with { StartPins = pins })),
			power: action => _postToMainThread(() => ExecuteStartPowerAction(action)),
			openFileLocation: ShellFileReveal.OpenFileLocation,
			uninstall: target => _confirmStoreAppUninstall(_settings(), target, () => Launch("ms-settings:appsfeatures")))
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
			_showNotification(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
		}
	}

	internal void SetPinnedAppSlot(int index)
	{
		LaunchSlot slot = ((index < _pinnedAppLauncher.Slots.Count) ? _pinnedAppLauncher.Slots[index] : LaunchSlot.Empty);
		if (!slot.IsEmpty)
		{
			foreach (IslandWindow window in _windows())
			{
				window.CloseUntilPointerLeaves();
			}
			if (!PinnedAppLauncher.TryLaunch(slot))
			{
				_showNotification(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
			}
			return;
		}
		foreach (IslandWindow window in _windows())
		{
			window.CloseUntilPointerLeaves();
		}
		_showAppSlotPicker(_settings(), GlimbarLocalization.TranslateFormat("Slot {0}", index + 1), (string selectedPath) =>
		{
			_queueSettingsEdit((AppSettings appSettings) =>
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
