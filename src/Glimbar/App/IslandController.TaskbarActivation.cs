using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int TaskbarHotKeyId = 45360;
	private const int TaskbarInputTimeoutMs = 1500;
	private const int ActivationRetryDelayMs = 50;
	private const int MaxActivationRetries = 40;

	private void HandleTaskbarThumbnailClick(TaskbarScene scene, int index, TaskbarPress press)
	{
		if (index < 0 || index >= scene.Tray.Count)
			return;

		var button = press.Button == TaskbarButton.Left ? MouseButton.Left : MouseButton.Right;
		TaskbarActivator.AllowForegroundActivation();
		_taskbarShellHost?.DispatchTrayMouseButton(scene.Tray[index].Id, button, press.Down, press.SlotOnScreen);
	}

	private void LaunchTaskbarAppByName(string name)
	{
		if (_primaryTaskbarOverlay == null)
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

		var apps = (_taskbarScene?.Apps ?? Array.Empty<TaskbarApp>())
			.Concat(_taskbarScenesByOverlay.Values.SelectMany(scene => scene.Apps)).ToList();
		var app = WindowsAppsFilter.FindMatchingApp(apps, name, GetStartMenuLaunchMap(GetBarPins(), _taskbarShellHost?.ShellState));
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

	private void ActivateTaskbarApp(TaskbarApp app)
	{
		if (!TryActivateHiddenTaskbarApp(app))
		{
			ExecuteTaskbarAppAction(app, ActiveTaskbarOverlay?.ForegroundBeforePress ?? 0, GetTaskbarWindowHandle(), "click");
		}
	}

	private void ExecuteTaskbarAppAction(TaskbarApp app, nint foregroundWindow, nint shellHostWindow, string actionLabel, bool numberKey = false)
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
				TrackExpectedTaskbarWindow(app.AppKey, shellHostWindow);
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
		if (!_taskbarHookActive || !_taskbarNumberKeysEnabled || _primaryTaskbarOverlay == null)
		{
			return false;
		}
		Interlocked.Exchange(ref _pendingTaskbarNumberKey, (Environment.TickCount64 << 8) | (uint)number);
		if (!Volatile.Read(in _taskbarNumberKeyWindowHooked))
		{
			PostToMainThread(ConsumePendingTaskbarNumberKey);
		}
		return true;
	}

	private void SyncTaskbarNumberKeys()
	{
		_taskbarNumberKeysEnabled = TaskbarNumberKeyNavigation.ShouldEnableNumberKeys(_settings.TaskbarNumberKeys, _primaryTaskbarOverlay != null);
		_startMenuClickTrackingEnabled = CanShowStartMenuOverlay();
		bool enabled = _taskbarNumberKeysEnabled || _startMenuClickTrackingEnabled;
		if (enabled == _taskbarHookActive)
			return;

		_taskbarHookActive = enabled;
		SetTaskbarNumberKeyHook(enabled);
		if (enabled)
		{
			_taskbarNumberKeyHook ??= new TaskbarNumberKeyHook(HandleTaskbarNumberKey, TryShowStartMenuFromTaskbarClick);
		}
		else
		{
			_taskbarNumberKeyHook?.Dispose();
			_taskbarNumberKeyHook = null;
		}
	}

	private void SetTaskbarNumberKeyHook(bool enabled)
	{
		if (enabled == _taskbarNumberKeyWindowHooked)
		{
			return;
		}
		nint handle = IslandWindow.Overlay.Handle;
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
		if (message == TaskbarHotKeyId && !TryOpenStartMenuWithinTimeout())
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
		if (_primaryTaskbarOverlay == null || _taskbarScene is not { } scene)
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
				_ => PostToMainThread(() => ActivateTaskbarAppByNumberWithRetry(appIndex, retryCount + 1)),
				TaskScheduler.Default);
			return;
		}

		_pendingStartLaunch = null;
		if (app.Windows.Count == 0)
		{
			var windows = GetTaskbarWindowsForApp(app.AppKey);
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
}
