using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Start;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Taskbar pointer and keyboard input: slot clicks, drag-hover activation, pin drag gestures,
// app activation and the Windows+number key hook.
internal sealed class TaskbarInputCoordinator
{
	private const int TaskbarHotKeyId = 45360;
	private const int TaskbarInputTimeoutMs = 1500;
	private const int ActivationRetryDelayMs = 50;
	private const int MaxActivationRetries = 40;

	private readonly Func<AppSettings> _settings;
	private readonly Func<TaskbarOverlayCoordinator> _getTaskbarOverlays;
	private readonly Func<TaskbarSceneCoordinator> _getTaskbarScenes;
	private readonly Func<TaskbarLayoutCoordinator> _getTaskbarLayout;
	private readonly Func<TaskbarFlyoutCoordinator> _getTaskbarFlyouts;
	private readonly Func<StartCoordinator> _getStart;
	private readonly Func<QuickSettingsCoordinator> _getQuickSettings;
	private readonly Action<Action> _postToMainThread;
	private readonly Func<nint> _overlayHandle;
	private readonly Action _ensureTaskbarShellHost;
	private readonly Action _toggleMediaPlayPause;
	private readonly Action _toggleFocusTimer;
	private readonly Action<TaskbarApp> _handleTaskbarAppHover;
	private readonly Func<TaskbarApp, bool> _tryActivateHiddenTaskbarApp;
	private readonly Func<string, List<TaskWindow>> _getTaskbarWindowsForApp;
	private readonly Action<TaskbarScene, TaskbarSlot, SKPointI> _handleTaskbarSlotContextMenu;
	private readonly Action<List<TrayMenuItem>, Action<int>, PixelPoint> _showTaskbarPopupMenu;
	private readonly Action<TaskbarApp, string?> _pinOrUnpinTaskbarApp;
	private readonly Action<string, nint> _trackExpectedWindow;

	private string _lastTaskbarLaunchName = "";
	private long _lastTaskbarLaunchTicks;
	private long _pendingTaskbarNumberKey = -1L;
	private bool _taskbarNumberKeyWindowHooked;
	private volatile bool _taskbarHookActive;
	private volatile bool _taskbarNumberKeysEnabled;
	private bool _startMenuEscapeSent;
	private int _startMenuActivationRetries;
	private TaskbarNumberKeyHook? _taskbarNumberKeyHook;

	internal TaskbarInputCoordinator(
		Func<AppSettings> settings,
		Func<TaskbarOverlayCoordinator> taskbarOverlays,
		Func<TaskbarSceneCoordinator> taskbarScenes,
		Func<TaskbarLayoutCoordinator> taskbarLayout,
		Func<TaskbarFlyoutCoordinator> taskbarFlyouts,
		Func<StartCoordinator> start,
		Func<QuickSettingsCoordinator> quickSettings,
		Action<Action> postToMainThread,
		Func<nint> overlayHandle,
		Action ensureTaskbarShellHost,
		Action toggleMediaPlayPause,
		Action toggleFocusTimer,
		Action<TaskbarApp> handleTaskbarAppHover,
		Func<TaskbarApp, bool> tryActivateHiddenTaskbarApp,
		Func<string, List<TaskWindow>> getTaskbarWindowsForApp,
		Action<TaskbarScene, TaskbarSlot, SKPointI> handleTaskbarSlotContextMenu,
		Action<List<TrayMenuItem>, Action<int>, PixelPoint> showTaskbarPopupMenu,
		Action<TaskbarApp, string?> pinOrUnpinTaskbarApp,
		Action<string, nint> trackExpectedWindow)
	{
		_settings = settings;
		_getTaskbarOverlays = taskbarOverlays;
		_getTaskbarScenes = taskbarScenes;
		_getTaskbarLayout = taskbarLayout;
		_getTaskbarFlyouts = taskbarFlyouts;
		_getStart = start;
		_getQuickSettings = quickSettings;
		_postToMainThread = postToMainThread;
		_overlayHandle = overlayHandle;
		_ensureTaskbarShellHost = ensureTaskbarShellHost;
		_toggleMediaPlayPause = toggleMediaPlayPause;
		_toggleFocusTimer = toggleFocusTimer;
		_handleTaskbarAppHover = handleTaskbarAppHover;
		_tryActivateHiddenTaskbarApp = tryActivateHiddenTaskbarApp;
		_getTaskbarWindowsForApp = getTaskbarWindowsForApp;
		_handleTaskbarSlotContextMenu = handleTaskbarSlotContextMenu;
		_showTaskbarPopupMenu = showTaskbarPopupMenu;
		_pinOrUnpinTaskbarApp = pinOrUnpinTaskbarApp;
		_trackExpectedWindow = trackExpectedWindow;
	}

	private TaskbarOverlayCoordinator TaskbarOverlays => _getTaskbarOverlays();
	private TaskbarSceneCoordinator TaskbarScenes => _getTaskbarScenes();
	private TaskbarLayoutCoordinator TaskbarLayout => _getTaskbarLayout();
	private TaskbarFlyoutCoordinator TaskbarFlyouts => _getTaskbarFlyouts();
	private StartCoordinator Start => _getStart();
	private QuickSettingsCoordinator QuickSettings => _getQuickSettings();
	private TaskbarScene? ActiveTaskbarScene => TaskbarScenes.GetScene(TaskbarOverlays.ActiveOverlay);

	internal bool NumberKeyWindowHooked => Volatile.Read(ref _taskbarNumberKeyWindowHooked);

	internal void AttachWindow(IslandWindow window)
	{
		window.Overlay.HotkeyPressed += HandleTaskbarHookMessage;
	}

	internal nint GetTaskbarWindowHandle()
	{
		return TaskbarOverlays.ActiveOverlay?.GetMonitorHandle() ?? 0;
	}

	private void HandleTaskbarThumbnailClick(TaskbarScene scene, int index, TaskbarPress press)
	{
		if (index < 0 || index >= scene.Tray.Count)
			return;

		var button = press.Button == TaskbarButton.Left ? MouseButton.Left : MouseButton.Right;
		TaskbarOverlays.ShellHost?.DispatchTrayMouseButton(scene.Tray[index].Id, button, press.Down, press.SlotOnScreen);
	}

	internal void LaunchTaskbarAppByName(string name)
	{
		if (TaskbarOverlays.PrimaryOverlay == null)
			return;

		const string source = "a tray icon with no click message";
		long now = Environment.TickCount64;
		bool repeated = string.Equals(name, _lastTaskbarLaunchName, StringComparison.OrdinalIgnoreCase)
			&& WindowsAppsFilter.IsWithinLaunchDebounce(now - _lastTaskbarLaunchTicks);
		if (!repeated)
		{
			_lastTaskbarLaunchName = name;
			_lastTaskbarLaunchTicks = now;
		}

		var apps = (TaskbarScenes.PrimaryScene?.Apps ?? Array.Empty<TaskbarApp>())
			.Concat(TaskbarScenes.ScenesByOverlay.Values.SelectMany(scene => scene.Apps)).ToList();
		var app = WindowsAppsFilter.FindMatchingApp(apps, name, TaskbarLayout.GetStartMenuLaunchMap(TaskbarLayout.GetBarPins(), TaskbarOverlays.ShellHost?.ShellState));
		// Repeated tray clicks can still raise a window that has finished opening.
		if (repeated && app?.Windows is not { Count: > 0 })
			return;
		if (app != null && (app.Windows is { Count: > 0 } || app.LaunchPath != null))
		{
			ExecuteTaskbarAppAction(app, 0, GetTaskbarWindowHandle(), source, numberKey: true);
			return;
		}
		if (TaskbarActivator.LoopDebugEnabled)
			AppLogger.Log($"Taskbar: {source}: {Path.GetFileName(name)} is not on the bar; started by its file");
		TaskbarShellHost.StartAppFromTaskbar(name, GetTaskbarWindowHandle());
	}

	internal void ActivateTaskbarApp(TaskbarApp app)
	{
		if (!_tryActivateHiddenTaskbarApp(app))
		{
			ExecuteTaskbarAppAction(app, TaskbarOverlays.ActiveOverlay?.ForegroundBeforePress ?? 0, GetTaskbarWindowHandle(), "click");
		}
	}

	internal void ExecuteTaskbarAppAction(TaskbarApp app, nint foregroundWindow, nint shellHostWindow, string actionLabel, bool numberKey = false)
	{
		var current = app with
		{
			Windows = app.Windows.Select(window => window with
			{
				IsActive = TaskbarActivator.IsAncestorOrSelf(window.Handle, foregroundWindow),
				IsMinimized = TaskbarActivator.IsMinimized(window.Handle)
			}).ToList().AsReadOnly()
		};
		var action = ResolveTaskbarAppAction(current, numberKey);
		if (TaskbarActivator.LoopDebugEnabled)
		{
			string process = TaskbarActivator.GetProcessName(foregroundWindow);
			string windows = string.Join(", ", current.Windows.Select(window =>
				$"0x{window.Handle:X} active={window.IsActive} minimized={window.IsMinimized}"));
			AppLogger.Log($"Taskbar: {actionLabel} on {app.Name}: front at click={process} 0x{foregroundWindow:X}, windows=[{windows}] -> {action.Kind} 0x{action.Window:X}");
		}

		switch (action.Kind)
		{
			case TaskbarAppActionKind.Launch when app.LaunchPath is { } path:
				TaskbarShellHost.StartAppFromTaskbar(path, shellHostWindow);
				_trackExpectedWindow(app.AppKey, shellHostWindow);
				break;
			case TaskbarAppActionKind.Activate:
				TaskbarActivator.ActivateWindow(action.Window);
				break;
			case TaskbarAppActionKind.Minimize:
				TaskbarActivator.RestoreAndFocusPopup(action.Window, foregroundWindow);
				break;
		}
	}

	internal static TaskbarAppAction ResolveTaskbarAppAction(TaskbarApp app, bool numberKey)
	{
		var action = TrayAppResolver.ResolveClickAction(app);
		return numberKey ? TaskbarNumberKeyNavigation.PreferActivationOverMinimize(action) : action;
	}

	private bool HandleTaskbarNumberKey(int number)
	{
		if (!_taskbarHookActive || !_taskbarNumberKeysEnabled || TaskbarOverlays.PrimaryOverlay == null)
		{
			return false;
		}
		Interlocked.Exchange(ref _pendingTaskbarNumberKey, (Environment.TickCount64 << 8) | (uint)number);
		if (!Volatile.Read(ref _taskbarNumberKeyWindowHooked))
		{
			_postToMainThread(ConsumePendingTaskbarNumberKey);
		}
		return true;
	}

	internal void SyncTaskbarNumberKeys()
	{
		_taskbarNumberKeysEnabled = TaskbarNumberKeyNavigation.ShouldEnableNumberKeys(_settings().TaskbarNumberKeys, TaskbarOverlays.PrimaryOverlay != null);
		Start.StartMenuClickTrackingEnabled = Start.CanShowStartMenuOverlay();
		bool enabled = _taskbarNumberKeysEnabled || Start.StartMenuClickTrackingEnabled;
		if (enabled == _taskbarHookActive)
			return;

		_taskbarHookActive = enabled;
		SetTaskbarNumberKeyHook(enabled);
		if (enabled)
		{
			_taskbarNumberKeyHook ??= new TaskbarNumberKeyHook(HandleTaskbarNumberKey, Start.TryShowStartMenuFromTaskbarClick);
		}
		else
		{
			_taskbarNumberKeyHook?.Dispose();
			_taskbarNumberKeyHook = null;
		}
	}

	internal void DisableTaskbarNumberKeyboardHook()
	{
		_taskbarHookActive = false;
		SetTaskbarNumberKeyHook(false);
		_taskbarNumberKeyHook?.Dispose();
		_taskbarNumberKeyHook = null;
	}

	private void SetTaskbarNumberKeyHook(bool enabled)
	{
		if (enabled == _taskbarNumberKeyWindowHooked)
		{
			return;
		}
		nint handle = _overlayHandle();
		if (!enabled)
		{
			Win32NativeApi.UnregisterHotKey(handle, TaskbarHotKeyId);
			Volatile.Write(ref _taskbarNumberKeyWindowHooked, value: false);
			return;
		}

		const uint winNoRepeat = 0x4008;
		var refused = new List<string>();
		foreach (ushort key in TaskbarNumberKeyHook._numberKeyVirtualKeys)
		{
			if (!Win32NativeApi.RegisterHotKey(handle, TaskbarHotKeyId, winNoRepeat, key))
			{
				refused.Add($"0x{key:X2} ({Marshal.GetLastWin32Error()})");
				continue;
			}
			TaskbarNumberKeyHook._numberKeyCode = key;
			Volatile.Write(ref _taskbarNumberKeyWindowHooked, value: true);
			if (TaskbarActivator.LoopDebugEnabled || refused.Count > 0)
			{
				string details = refused.Count > 0 ? $" (Windows refused {string.Join(", ", refused)})" : "";
				AppLogger.Log($"Taskbar: the Windows key with a number is handed on through key 0x{key:X2}{details}");
			}
			return;
		}
		AppLogger.Log($"Taskbar: Windows let Glimbar have no key to hand the Windows key with a number on through ({string.Join(", ", refused)}); it may not bring a window forward");
	}

	private void HandleTaskbarHookMessage(int message)
	{
		if (message == TaskbarHotKeyId && !Start.TryOpenStartMenuWithinTimeout())
		{
			ConsumePendingTaskbarNumberKey();
		}
	}

	internal static bool IsTaskbarInputTimely(long queuedAt, long now) =>
		queuedAt >= 0 && now - queuedAt <= TaskbarInputTimeoutMs;

	private void ConsumePendingTaskbarNumberKey()
	{
		long pending = Interlocked.Exchange(ref _pendingTaskbarNumberKey, -1L);
		if (IsTaskbarInputTimely(pending >> 8, Environment.TickCount64))
			ActivateTaskbarAppByNumber((int)(pending & 0xFF));
	}

	private void ActivateTaskbarAppByNumber(int appIndex)
	{
		ActivateTaskbarAppByNumberWithRetry(appIndex, 0);
	}

	private void ActivateTaskbarAppByNumberWithRetry(int appIndex, int retryCount)
	{
		if (TaskbarOverlays.PrimaryOverlay == null || TaskbarScenes.PrimaryScene is not { } scene)
			return;

		var app = TaskbarNumberKeyNavigation.GetAppAtSlot(scene.Apps, appIndex);
		if (app == null)
		{
			if (TaskbarActivator.LoopDebugEnabled)
				AppLogger.Log($"Taskbar: the Windows key with a number: no app at place {appIndex + 1} (the bar has {scene.Apps.Count})");
			return;
		}

		if (retryCount == 0)
		{
			_startMenuEscapeSent = false;
			_startMenuActivationRetries = 0;
		}
		nint foreground = Win32NativeApi.GetForegroundWindow();
		bool startInForeground = TaskbarActivator.IsTaskbarProcess(foreground);
		if (startInForeground && !_startMenuEscapeSent && !TaskbarActivator.IsWindowsKeyDown())
		{
			_startMenuEscapeSent = true;
			KeyboardInputSender.TrySendChord(27);
		}
		if (ShouldRetryTaskbarActivation(retryCount, startInForeground, foreground, ref _startMenuActivationRetries))
		{
			Task.Delay(ActivationRetryDelayMs).ContinueWith(
				_ => _postToMainThread(() => ActivateTaskbarAppByNumberWithRetry(appIndex, retryCount + 1)),
				TaskScheduler.Default);
			return;
		}

		Start.PendingLaunch = null;
		if (app.Windows.Count == 0)
		{
			var windows = _getTaskbarWindowsForApp(app.AppKey);
			if (windows.Count > 0)
				app = app with { Windows = windows };
		}
		bool retried = retryCount > 0;
		string label = $"the Windows key with {(appIndex + 1) % 10}{(retried ? " (Start shut first)" : "")}";
		ExecuteTaskbarAppAction(app, foreground, 0, label, numberKey: retried);
	}

	internal static bool ShouldRetryTaskbarActivation(int retryCount, bool startInForeground, nint foreground, ref int foregroundSamples)
	{
		if (!startInForeground && retryCount == 0)
			return false;

		// After dismissing Start, wait for two consecutive non-empty foreground samples.
		foregroundSamples = startInForeground || foreground == 0 ? 0 : foregroundSamples + 1;
		return foregroundSamples < 2 && retryCount < MaxActivationRetries;
	}

	private IEnumerable<TaskWindow> EnumerateTaskWindows()
	{
		return (TaskbarScenes.PrimaryScene?.Apps ?? Array.Empty<TaskbarApp>()).Concat(TaskbarScenes.ScenesByOverlay.Values.SelectMany(taskbarScene => taskbarScene.Apps)).SelectMany(taskbarApp => taskbarApp.Windows);
	}

	internal static bool InputClickTogglesMode(global::Glimbar.Core.Common.LanguageTag.LanguageTagValue? input,
		float clickX, float slotMidX)
	{
		if (input is not { IsCompact: true } value)
		{
			return false;
		}
		// Pinyin shows two glyphs: the mode glyph toggles Chinese/English, while the
		// IME glyph switches keyboards. Other compact labels are a single mode glyph.
		return value.InputMethod != "拼" || clickX < slotMidX;
	}

	internal static bool SlotUsesNativeRightClick(TaskbarSlotKind kind)
	{
		return kind is TaskbarSlotKind.Quick or TaskbarSlotKind.Input;
	}

	internal void HandleTaskbarClick(TaskbarPress press)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is null)
		{
			return;
		}
		TaskbarSlot slot = press.Slot;
		if (slot.Kind != TaskbarSlotKind.Start)
		{
			Start.PendingLaunch = null;
		}
		if (slot.Kind == TaskbarSlotKind.Tray)
		{
			HandleTaskbarThumbnailClick(scene, slot.Index, press);
		}
		else
		{
			if (press.Down)
			{
				return;
			}
			if (press.Button == TaskbarButton.Right && !SlotUsesNativeRightClick(slot.Kind))
			{
				_handleTaskbarSlotContextMenu(scene, slot, press.Point);
				return;
			}
			switch (slot.Kind)
			{
				case TaskbarSlotKind.Start:
					Start.OpenStartMenu();
					break;
				case TaskbarSlotKind.App:
					if (slot.Index < scene.Apps.Count)
					{
						_handleTaskbarAppHover(scene.Apps[slot.Index]);
					}
					break;
				case TaskbarSlotKind.Extra:
					if (slot.Index == 0)
					{
						_toggleMediaPlayPause();
						_ensureTaskbarShellHost();
					}
					else
					{
						_toggleFocusTimer();
						_ensureTaskbarShellHost();
					}
					break;
				case TaskbarSlotKind.TrayMore:
					TaskbarFlyouts.ShowTrayIconFlyout(scene, press);
					break;
				case TaskbarSlotKind.AppsMore:
					TaskbarFlyouts.ShowAppIconFlyout(scene, press);
					break;
				case TaskbarSlotKind.Quick:
					QuickSettings.HandleQuickSettingsClick(scene, press);
					break;
				case TaskbarSlotKind.Clock:
				case TaskbarSlotKind.Bell:
					if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && TaskbarOverlays.Cards is { } cards && (slot.Kind == TaskbarSlotKind.Clock || cards.NotificationsEnabled) && TaskbarOverlays.ActiveOverlay?.IsVertical() == false)
					{
						cards.ShowTrayCard(press.SlotOnScreen, slot.Kind == TaskbarSlotKind.Clock ? TrayCardKind.Calendar : TrayCardKind.Notifications);
						break;
					}
					TaskbarFlyouts.BeginNotificationCenterPlacement(TaskbarOverlays.ActiveOverlay, press.SlotOnScreen);
					ShellPanelLauncher.OpenNotificationCenter();
					break;
				case TaskbarSlotKind.Input:
					if (press.Button == TaskbarButton.Right)
						ShowInputIndicatorContextMenu(press.Point);
					else
						QuickSettings.CycleKeyboardLayout(InputClickTogglesMode(scene.Input, press.Point.X, press.SlotOnScreen.MidX));
					break;
				case TaskbarSlotKind.Desktop:
					TaskbarDesktopMinimizer.MinimizeFullscreenWindows(EnumerateTaskWindows());
					break;
				case TaskbarSlotKind.Divider:
				case TaskbarSlotKind.Tray:
					break;
			}
		}
	}

	private void ShowInputIndicatorContextMenu(SKPointI clickPoint)
	{
		const int languagePreferences = 1;
		_showTaskbarPopupMenu(
		[
			new TrayMenuItem(languagePreferences, GlimbarLocalization.Translate("Language preferences"))
		], command =>
		{
			if (command == languagePreferences)
				TaskbarShellHost.StartApp("ms-settings:regionlanguage");
		}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
	}

	internal void ActivateTaskbarSlot(TaskbarOverlayController bar, TaskbarSlot slot)
	{
		TaskbarScene? scene = TaskbarScenes.GetScene(bar);
		if (scene is null)
		{
			return;
		}
		switch (slot.Kind)
		{
			case TaskbarSlotKind.App:
				if (slot.Index >= 0 && slot.Index < scene.Apps.Count)
				{
					nint? activationTarget = global::Glimbar.Core.Taskbar.Model.TrayAppResolver.GetActivationTargetIfInactive(scene.Apps[slot.Index]);
					if (activationTarget.HasValue)
					{
						nint targetWindow = activationTarget.GetValueOrDefault();
						AppLogger.Log("Taskbar: a drag held over " + scene.Apps[slot.Index].Name + ": its window comes forward");
						TaskbarActivator.ActivateWindow(targetWindow);
					}
				}
				break;
			case TaskbarSlotKind.Desktop:
				AppLogger.Log("Taskbar: a drag held over the desktop button: the desktop shows");
				TaskbarDesktopMinimizer.MinimizeFullscreenWindows(EnumerateTaskWindows());
				break;
		}
	}

	internal bool IsTaskbarAppRunning(TaskbarOverlayController bar, TaskbarSlot slot)
	{
		if (slot.Kind == TaskbarSlotKind.App)
		{
			TaskbarScene? scene = TaskbarScenes.GetScene(bar);
			if (scene is not null && slot.Index >= 0 && slot.Index < scene.Apps.Count)
			{
				return scene.Apps[slot.Index].IsPinned;
			}
		}
		return false;
	}

	internal void ReorderTaskbarPins(int from, int toIndex)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is null)
		{
			return;
		}
		string[] pinnedKeys = (from app in scene.Apps
							   where app.IsPinned
							   select app.AppKey).ToArray();
		if (from < pinnedKeys.Length && toIndex < pinnedKeys.Length)
		{
			IReadOnlyList<string> reorderedKeys = global::Glimbar.Core.Taskbar.Model.TaskbarSlotSorter.MoveItem(pinnedKeys, from, toIndex);
			AppLogger.Log($"Taskbar: pin {(from app in scene.Apps
										   where app.IsPinned
										   select app).ElementAt(from).Name} moved from place {from + 1} to {toIndex + 1}");
			TaskbarLayout.MutateTaskbarPins((IReadOnlyList<TaskbarPin> pins) => global::Glimbar.Core.Taskbar.Model.TaskbarSlotSorter.OrderByKeySequence(pins, TaskbarPinStore.GetFirstPinnedAppKey, reorderedKeys));
			_ensureTaskbarShellHost();
		}
	}

	internal void UnpinTaskbarSlot(TaskbarSlot slot)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is not null && slot.Kind == TaskbarSlotKind.App && slot.Index >= 0 && slot.Index < scene.Apps.Count)
		{
			TaskbarApp app = scene.Apps[slot.Index];
			if (app.IsPinned)
			{
				AppLogger.Log("Taskbar: pin " + app.Name + " dragged off the bar: unpinned");
				_pinOrUnpinTaskbarApp(app, null);
				_ensureTaskbarShellHost();
			}
		}
	}

	internal void PinDroppedTaskbarApps(IReadOnlyList<string> paths, int insertionIndex)
	{
		string[] pinnedKeys = ActiveTaskbarScene?.Apps.Where((TaskbarApp app) => app.IsPinned).Select((TaskbarApp app) => app.AppKey)
			.ToArray() ?? Array.Empty<string>();
		string? insertBefore = ((insertionIndex >= 0 && insertionIndex < pinnedKeys.Length) ? pinnedKeys[insertionIndex] : null);
		TaskbarPin[] droppedPins = paths.Select(TaskbarPinStore.CreatePin).OfType<TaskbarPin>().ToArray();
		if (droppedPins.Length != 0)
		{
			AppLogger.Log($"Taskbar: {droppedPins.Length} app(s) dropped on the bar to pin, at place {insertionIndex + 1} ({string.Join(", ", droppedPins.Select((TaskbarPin taskbarPin) => taskbarPin.Name))})");
			TaskbarLayout.MutateTaskbarPins((IReadOnlyList<TaskbarPin> pins) => global::Glimbar.Core.Common.TaskbarItemLayout.MergeUnique(pins, droppedPins, insertBefore, GetTaskbarPinName));
		}
	}

	private static string GetTaskbarPinName(TaskbarPin pin)
	{
		string text = TaskbarPinStore.GetFirstPinnedAppKey(pin);
		if (text == null || text.Length <= 0)
		{
			return pin.Path;
		}
		return text;
	}
}
