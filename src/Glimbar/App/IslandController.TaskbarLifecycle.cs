using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleTaskbarTickError(string operation, Exception error, double nowSeconds, ref int errorCount)
	{
		errorCount++;
		if (errorCount == 1 || errorCount % 20 == 0)
		{
			AppLogger.Log($"Taskbar {operation} failed ({errorCount} in a row): {error}");
		}
		if (errorCount < 60)
		{
			return;
		}
		AppLogger.Log("Taskbar: Glimbar's taskbar keeps failing; Windows' is back, and it is tried again in a minute");
		_taskbarFrameErrorCount = (_taskbarPlacementErrorCount = 0);
		_nextTaskbarRebuildAt = nowSeconds + 60.0;
		try
		{
			TeardownTaskbarOverlays(false);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: taking it down: " + exception.Message);
			_primaryTaskbarOverlay = null;
			_taskbarShellHost = null;
		}
	}

	private void TickTaskbarGuard()
	{
		if (_primaryTaskbarOverlay == null || _taskbarNeedsRebuild || !_taskbarScreenFacts.IsUnchanged(CollectScreenFacts()))
		{
			_taskbarNeedsRebuild = true;
			return;
		}
		foreach (TaskbarOverlayController item in GetTaskbarOverlays())
		{
			item.UpdateOverlayBounds();
		}
		_taskbarGuardChangeCount++;
		double totalSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (!(totalSeconds - _lastTaskbarGuardTick < 60.0))
		{
			_lastTaskbarGuardTick = totalSeconds;
			AppLogger.Log($"Taskbar: Windows announced a change of screens, and the screens are as they were ({_taskbarGuardChangeCount} since the last line); the taskbar stays up");
			_taskbarGuardChangeCount = 0;
		}
	}

	private static List<ScreenFacts> CollectScreenFacts()
	{
		return Win32NativeApi.EnumerateMonitors().Select(monitor =>
		{
			var entry = monitor;
			return new ScreenFacts(Win32NativeApi.GetMonitorDeviceName(in entry), entry.Bounds.Left, entry.Bounds.Top, entry.Bounds.Right, entry.Bounds.Bottom, (entry.Flags & 1) != 0, Win32NativeApi.GetMonitorDpi(in entry, 96u));
		}).ToList();
	}

	private void RebuildTaskbarOverlays(double nowSeconds)
	{
		_taskbarNeedsRebuild = false;
		_taskbarScreenFacts.Capture(CollectScreenFacts());
		bool enabled = ShouldUseCustomTaskbar();
		TeardownTaskbarOverlays(keepShellHost: enabled);
		if (!enabled)
		{
			return;
		}
		try
		{
			MonitorInfo primaryMonitor = Win32NativeApi.EnumerateMonitors().FirstOrDefault((MonitorInfo monitor) => (monitor.Flags & 1) != 0);
			if (primaryMonitor.Size == 0)
			{
				_nextTaskbarRebuildAt = nowSeconds + 60.0;
				return;
			}
			StartupProfiler.RecordMilestoneOnce("the bar is being built");
			TaskbarOverlayController overlay = new TaskbarOverlayController
			{
				ReduceMotion = ShouldReduceTaskbarMotion()
			};
			_taskbarTopmost = UsesIslandTaskbarStyle();
			_taskbarSide = IslandSide;
			_taskbarPosition = _settings.Position;
			overlay.InitializeOverlay(primaryMonitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, GetSideReservedHeight(primaryMonitor, _taskbarSide));
			overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
			overlay.SlotClicked += (TaskbarPress press) =>
			{
				_lastTaskbarOverlay = overlay;
				HandleTaskbarClick(press);
			};
			overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
			{
				_quickSettings.HandleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
			};
			overlay.DragHoverActivationRequested += (TaskbarSlot hoveredSlot) =>
			{
				ActivateTaskbarSlot(overlay, hoveredSlot);
			};
			overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => IsTaskbarAppRunning(overlay, runningSlot);
			BindTaskbarOrdering(overlay);
			overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
			{
				_lastTaskbarOverlay = overlay;
				ReorderTaskbarPins(fromIndex, toIndex);
			};
			overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
			{
				_lastTaskbarOverlay = overlay;
				UnpinTaskbarSlot(unpinnedSlot);
			};
			overlay.FilesDropped += (IReadOnlyList<string> paths, int insertIndex) =>
			{
				_lastTaskbarOverlay = overlay;
				PinDroppedTaskbarApps(paths, insertIndex);
			};
			overlay.DisplayChanged += TickTaskbarGuard;
			overlay.Window.CloseRequested = () =>
			{
				Win32NativeApi.PostMessage(IslandWindow.Overlay.Handle, 16u, 0, 0);
			};
			overlay.Window.TaskbarCreated += OnTaskbarGuardChanged;
			overlay.Window.WorkAreaChanged += _taskbarWorkAreaBroker.OnWorkAreaChanged;
			_lastTaskbarGuardHandle = TaskbarGuard.GetPrimaryTaskbarHandle();
			_primaryTaskbarOverlay = overlay;
			SyncTaskbarNumberKeys();
			_taskbarAllMonitorsEnabled = _settings.TaskbarEveryScreen;
			if (_taskbarAllMonitorsEnabled)
			{
				CreateSecondaryTaskbarBars();
			}
			_taskbarPinWatcher = CreateTaskbarPinWatcher();
			_taskbarPinsDirty = true;
			_tray.ApplyTaskbarAutoHide();
			overlay.RefreshAppBar();
			if (_networkStatusMonitor == null)
			{
				_networkStatusMonitor = new NetworkStatusMonitor();
				_networkStatusMonitor.NetworkChanged += InvalidateIsland;
			}
			(_taskbarShellHost = GetOrCreateTaskbarShellHost((int)MathF.Round(24f * overlay.DpiScale))).SetTrayPlacement(overlay.StripScreenBounds, overlay.IslandSide);
			_barInputs = null;
			AppLogger.Log("Taskbar: Glimbar's taskbar is up");
		}
		catch (Exception exception)
		{
			_taskbarScreenFacts.Invalidate();
			AppLogger.Log("Taskbar: Glimbar's taskbar could not start, Windows' stays for now: " + exception);
			TeardownTaskbarOverlays(false);
			_nextTaskbarRebuildAt = nowSeconds + 60.0;
		}
	}

	private void CreateSecondaryTaskbarBars()
	{
		foreach (MonitorInfo monitor in from candidate in Win32NativeApi.EnumerateMonitors()
										where (candidate.Flags & 1) == 0
										select candidate)
		{
			TaskbarOverlayController overlay = new TaskbarOverlayController
			{
				ReduceMotion = ShouldReduceTaskbarMotion()
			};
			try
			{
				overlay.InitializeOverlay(monitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, GetSideReservedHeight(monitor, _taskbarSide));
				overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
				overlay.SlotClicked += (TaskbarPress press) =>
				{
					_lastTaskbarOverlay = overlay;
					HandleTaskbarClick(press);
				};
				overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
				{
					_quickSettings.HandleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
				};
				overlay.DragHoverActivationRequested += (TaskbarSlot clickedSlot) =>
				{
					ActivateTaskbarSlot(overlay, clickedSlot);
				};
				overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => IsTaskbarAppRunning(overlay, runningSlot);
				BindTaskbarOrdering(overlay);
				overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
				{
					_lastTaskbarOverlay = overlay;
					ReorderTaskbarPins(fromIndex, toIndex);
				};
				overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
				{
					_lastTaskbarOverlay = overlay;
					UnpinTaskbarSlot(unpinnedSlot);
				};
				overlay.FilesDropped += (IReadOnlyList<string> items, int insertIndex) =>
				{
					_lastTaskbarOverlay = overlay;
					PinDroppedTaskbarApps(items, insertIndex);
				};
				overlay.DisplayChanged += TickTaskbarGuard;
				overlay.Window.CloseRequested = () =>
				{
					Win32NativeApi.PostMessage(IslandWindow.Overlay.Handle, 16u, 0, 0);
				};
				overlay.RefreshAppBar();
				_secondaryTaskbarOverlays.Add(overlay);
			}
			catch (Exception exception)
			{
				_taskbarScreenFacts.Invalidate();
				AppLogger.Log($"Taskbar: no bar on the screen at {monitor.Bounds.Left},{monitor.Bounds.Top}: {exception.Message}");
				overlay.Dispose();
			}
		}
		if (_secondaryTaskbarOverlays.Count > 0)
		{
			AppLogger.Log($"Taskbar: Glimbar's taskbar on {_secondaryTaskbarOverlays.Count} more screen(s)");
		}
	}

	private void OnTaskbarGuardChanged()
	{
		nint primaryTaskbar = TaskbarGuard.GetPrimaryTaskbarHandle();
		if (primaryTaskbar != _lastTaskbarGuardHandle)
		{
			_lastTaskbarGuardHandle = primaryTaskbar;
			AppLogger.Log("Taskbar: Explorer restarted; Glimbar's taskbar is built again");
			_taskbarNeedsRebuild = true;
			_nextTaskbarRebuildAt = _uptimeStopwatch.Elapsed.TotalSeconds + 2.0;
		}
	}

	private TaskbarShellHost GetOrCreateTaskbarShellHost(int heightPixels)
	{
		TaskbarShellHost? retiredHost = _retiredTaskbarShellHost;
		if (retiredHost != null && retiredHost.GetIconSize() == heightPixels)
		{
			_retiredTaskbarShellHost = null;
			retiredHost.ResumeShellIntegration();
			return retiredHost;
		}
		TaskbarShellHost newHost = new TaskbarShellHost(heightPixels);
		newHost.ShellStateChanged += InvalidateIsland;
		newHost.TrayAppLaunchRequested += (string text) =>
		{
			PostToMainThread(() =>
			{
				LaunchTaskbarAppByName(text);
			});
		};
		return newHost;
	}

	private void DisposeRetiredShellHost()
	{
		_retiredTaskbarShellHost?.Dispose();
		_retiredTaskbarShellHost = null;
	}

	private void TeardownTaskbarOverlays(bool keepShellHost = false)
	{
		_tray.ReleaseAllTrayHover();
		if (!keepShellHost && _networkStatusMonitor is { } monitor)
		{
			monitor.NetworkChanged -= InvalidateIsland;
			monitor.Dispose();
			_networkStatusMonitor = null;
		}
		DisposeTaskbarPreview();
		_taskbarPinWatcher?.Dispose();
		_taskbarPinWatcher = null;
		if (keepShellHost && _taskbarShellHost != null)
		{
			DisposeRetiredShellHost();
			_retiredTaskbarShellHost = _taskbarShellHost;
			_retiredTaskbarShellHost.SuspendShellIntegration();
		}
		else
		{
			_taskbarShellHost?.Dispose();
		}
		_taskbarShellHost = null;
		foreach (TaskbarOverlayController item in _secondaryTaskbarOverlays)
		{
			item.Dispose();
		}
		_secondaryTaskbarOverlays.Clear();
		_taskbarScenesByOverlay.Clear();
		_lastTaskbarOverlay = null;
		_taskbarFlyouts.RestoreNotificationCenterPosition();
		_primaryTaskbarOverlay?.Dispose();
		_primaryTaskbarOverlay = null;
		_barPlacements = null;
		BarPlacementCalculator.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
		_taskbarWorkAreaBroker.Release();
		if (!ShouldUseCustomTaskbar())
		{
			_taskbarHookActive = false;
			SetTaskbarNumberKeyHook(false);
			_taskbarNumberKeyHook?.Dispose();
			_taskbarNumberKeyHook = null;
		}
		_taskbarScene = null;
		_barInputs = null;
	}
}
