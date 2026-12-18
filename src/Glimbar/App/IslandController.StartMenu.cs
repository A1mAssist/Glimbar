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
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void OpenStartMenu()
	{
		nint monitor = GetTaskbarWindowHandle();
		StartMenuOpenRoute route = StartMenuController.PlanStartMenuOpen(
			_settings.OwnStart,
			_primaryTaskbarOverlay != null,
			_secondaryTaskbarOverlays.Count,
			monitor,
			StartMenuController.WindowsBuild);
		if (route == StartMenuOpenRoute.GlimbarOverlay)
		{
			ShowStartMenuOverlay(ActiveTaskbarOverlay, OpenTiming.CaptureNow().Asked);
			return;
		}

		nint foreground = ActiveTaskbarOverlay?.ForegroundBeforePress ?? 0;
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
				_settings.OwnStart,
				key => KeyboardInputSender.TrySendChord(key),
				AppLogger.Log);
			return;
		}
		if (route == StartMenuOpenRoute.WindowsKeyFallback)
		{
			KeyboardInputSender.TrySendChord(91);
			return;
		}

		var known = (_taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>())
			.Select(window => window.Handle).ToHashSet();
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

	private void TrackStartLaunch(double nowSeconds)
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

		var windows = _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>();
		var target = launch.SelectWindow(windows, foreground, nowSeconds, _taskbarProgressMode != 0, IsWindowUnderCursor);
		if (target is null)
			return;

		_pendingStartLaunch = null;
		if (AltTabWindowOrderQuery.EnsureWindowOnMonitor(target.Handle, launch.Monitor))
		{
			string action = launch.Known.Contains(target.Handle) ? "came forward" : "opened";
			AppLogger.Log($"Taskbar: {target.AppKey} {action} from Start on another screen; moved to Start's screen");
		}
	}

	private bool CanShowStartMenuOverlay() => _settings.OwnStart && _primaryTaskbarOverlay != null;

	private bool TryShowStartMenuFromTaskbarClick()
	{
		if (!_startMenuClickTrackingEnabled || _primaryTaskbarOverlay == null)
		{
			return false;
		}
		Interlocked.Exchange(ref _startMenuClickTick, Environment.TickCount64);
		if (!Volatile.Read(in _taskbarNumberKeyWindowHooked))
		{
			PostToMainThread(() => TryOpenStartMenuWithinTimeout());
		}
		return true;
	}

	private bool TryOpenStartMenuWithinTimeout()
	{
		long clickTick = Interlocked.Exchange(ref _startMenuClickTick, -1L);
		if (clickTick < 0)
			return false;
		if (!IsTaskbarInputTimely(clickTick, Environment.TickCount64))
		{
			AppLogger.Log($"Start: the Windows key waited {Environment.TickCount64 - clickTick} ms for Glimbar and was let go");
			return false;
		}
		ShowStartMenuOverlay(null, clickTick);
		return true;
	}

	private void ShowStartMenuOverlay(TaskbarOverlayController? overlay, long clickTickCount)
	{
		overlay ??= _primaryTaskbarOverlay;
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
		var settings = _settings;
		var timing = new OpenTiming(clickTickCount, Environment.TickCount64);
		UiDispatcher.Post(() => WindowServices.StartMenu.Toggle(settings, anchor, actions, timing));
	}

	private StartActions CreateStartMenuActions()
	{
		void Launch(string path) => PostToMainThread(() => TaskbarShellHost.StartApp(path));

		return new StartActions(
			launch: Launch,
			launchAsAdmin: path => PostToMainThread(() => TaskbarShellHost.StartAppAsAdministrator(path)),
			pinToTaskbar: (path, name) => PostToMainThread(() => MutateTaskbarPins(pins => PinFromStart(pins, path, name))),
			savePins: pins => PostToMainThread(() => QueueSettingsEdit(settings => settings with { StartPins = pins })),
			power: action => PostToMainThread(() => ExecuteStartPowerAction(action)),
			openFileLocation: ShellFileReveal.OpenFileLocation,
			uninstall: target => WindowServices.Dialogs.ConfirmStoreAppUninstall(_settings, target, () => Launch("ms-settings:appsfeatures")))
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
}
