using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Tray;
using Glimbar.App.Runtime;
using Glimbar.Core.Motion;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

// Owns taskbar overlay instances and the Windows shell, tray and work-area resources tied to their lifetime.
internal sealed class TaskbarOverlayHost : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _postToMainThread;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly TaskbarInputCoordinator _taskbarInput;
	private readonly Action _invalidateIsland;
	private readonly Action _resetBarPlacements;
	// These collaborators are built later in composition and read the host back lazily, so they attach after construction.
	private QuickSettingsCoordinator _quickSettings = null!;
	private TaskbarLayoutCoordinator _taskbarLayout = null!;
	private TaskbarSceneCoordinator _taskbarScenes = null!;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;
	private TrayCoordinator _tray = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private CardRecorderCoordinator _cardRecorder = null!;

	private TaskbarOverlayController? _primaryTaskbarOverlay;
	private readonly List<TaskbarOverlayController> _secondaryTaskbarOverlays = new List<TaskbarOverlayController>();
	private bool _taskbarAllMonitorsEnabled;
	private bool _taskbarTopmost;
	private IslandSide _taskbarSide = IslandSide.Bottom;
	private IslandPosition _taskbarPosition;
	private TaskbarOverlayController? _lastTaskbarOverlay;
	private TaskbarShellHost? _taskbarShellHost;
	private NetworkStatusMonitor? _networkStatusMonitor;
	private volatile bool _taskbarNeedsRebuild;
	private readonly TaskbarWorkAreaBroker _taskbarWorkAreaBroker = new TaskbarWorkAreaBroker();
	private readonly TaskbarShellServices _taskbarShellServices = new TaskbarShellServices();
	private double _nextTaskbarRebuildAt;
	private readonly ScreenLayoutCache _taskbarScreenFacts = new ScreenLayoutCache();
	private double _lastTaskbarGuardTick = double.NegativeInfinity;
	private int _taskbarGuardChangeCount;
	private nint _lastTaskbarGuardHandle;
	private TaskbarShellHost? _retiredTaskbarShellHost;

	internal TaskbarOverlayHost(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> postToMainThread,
		IReadOnlyList<IslandWindow> islandWindows,
		TaskbarInputCoordinator taskbarInput,
		Action invalidateIsland,
		Action resetBarPlacements)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_postToMainThread = postToMainThread;
		_islandWindows = islandWindows;
		_taskbarInput = taskbarInput;
		_invalidateIsland = invalidateIsland;
		_resetBarPlacements = resetBarPlacements;
	}

	internal void AttachCollaborators(
		QuickSettingsCoordinator quickSettings,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarSceneCoordinator taskbarScenes,
		TaskbarPreviewCoordinator taskbarPreviews,
		TrayCoordinator tray,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		CardRecorderCoordinator cardRecorder)
	{
		_quickSettings = quickSettings;
		_taskbarLayout = taskbarLayout;
		_taskbarScenes = taskbarScenes;
		_taskbarPreviews = taskbarPreviews;
		_tray = tray;
		_taskbarFlyouts = taskbarFlyouts;
		_cardRecorder = cardRecorder;
	}

	private AppSettings _settings => _settingsStore.Current;

	internal TaskbarOverlayController? PrimaryOverlay => _primaryTaskbarOverlay;
	internal List<TaskbarOverlayController> SecondaryOverlays => _secondaryTaskbarOverlays;
	internal TaskbarShellHost? ShellHost => _taskbarShellHost;
	internal NetworkStatusMonitor? NetworkStatusMonitor => _networkStatusMonitor;
	internal TaskbarWorkAreaBroker WorkAreaBroker => _taskbarWorkAreaBroker;
	internal TaskbarOverlayController? ActiveOverlay => _lastTaskbarOverlay ?? _primaryTaskbarOverlay;
	internal TrayCardCoordinator? Cards { get; set; }

	internal bool IsRebuildDue(double nowSeconds) =>
		nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild();

	internal void SetMinimizeTargets(IReadOnlyList<BarPlacementCalculator.BarPlaces> targets) =>
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(targets);

	internal void CheckForAdapterChange()
	{
		foreach (var overlay in GetTaskbarOverlays())
			overlay.CheckForAdapterChange();
	}

	internal void EnsureShellHost(nint? targetWindow = null)
	{
		nint? foregroundWindow = targetWindow ?? ActiveOverlay?.LastPolledForegroundWindow;
		if (!foregroundWindow.HasValue) return;
		nint window = foregroundWindow.GetValueOrDefault();
		if (window != 0 && !TaskbarActivator.IsMinimized(window))
			TaskbarActivator.ActivateWindow(window);
	}

	internal void ReleaseTaskbarWorkArea()
	{
		foreach (var overlay in GetTaskbarOverlays())
			overlay.ReleaseAppBar();
		_taskbarWorkAreaBroker.Release();
	}

	public void Dispose()
	{
		TeardownTaskbarOverlays(false);
		DisposeRetiredShellHost();
	}

	internal void BackOffAndTeardown(double nowSeconds)
	{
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

	internal void TickTaskbarGuard()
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

	internal static List<ScreenFacts> CollectScreenFacts()
	{
		return Win32NativeApi.EnumerateMonitors().Select(monitor =>
		{
			var entry = monitor;
			return new ScreenFacts(Win32NativeApi.GetMonitorDeviceName(in entry), entry.Bounds.Left, entry.Bounds.Top, entry.Bounds.Right, entry.Bounds.Bottom, (entry.Flags & 1) != 0, Win32NativeApi.GetMonitorDpi(in entry, 96u));
		}).ToList();
	}

	internal void RebuildTaskbarOverlays(double nowSeconds)
	{
		_taskbarNeedsRebuild = false;
		_taskbarScreenFacts.Capture(CollectScreenFacts());
		bool enabled = _taskbarLayout.ShouldUseCustomTaskbar();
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
			_taskbarTopmost = _taskbarLayout.UsesIslandTaskbarStyle();
			_taskbarSide = _taskbarLayout.Side;
			_taskbarPosition = _settings.Position;
			overlay.InitializeOverlay(primaryMonitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide,
				_taskbarLayout.GetSideReservedHeight(primaryMonitor, _taskbarSide), _settings.TaskbarScale, _settings.TaskbarIconScale);
			overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
			WireOverlay(overlay, primary: true);
			_lastTaskbarGuardHandle = TaskbarGuard.GetPrimaryTaskbarHandle();
			_primaryTaskbarOverlay = overlay;
			_taskbarInput.SyncTaskbarNumberKeys();
			_taskbarAllMonitorsEnabled = _settings.TaskbarEveryScreen;
			if (_taskbarAllMonitorsEnabled)
			{
				CreateSecondaryTaskbarBars();
			}
			_taskbarLayout.BeginWatchingPins();
			_tray.ApplyTaskbarAutoHide();
			overlay.RefreshAppBar();
			if (_networkStatusMonitor == null)
			{
				_networkStatusMonitor = new NetworkStatusMonitor();
				_networkStatusMonitor.NetworkChanged += _invalidateIsland;
			}
			// These caches also feed tray and preview artwork, so shrinking app icons keeps at least baseline resolution.
			int iconSize = (int)MathF.Round(24f * overlay.RenderScale * MathF.Max(1f, overlay.TaskbarIconScalePercent / 100f));
			(_taskbarShellHost = GetOrCreateTaskbarShellHost(iconSize)).SetTrayPlacement(overlay.StripScreenBounds, overlay.IslandSide);
			_taskbarScenes.Inputs = null;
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

	private void WireOverlay(TaskbarOverlayController overlay, bool primary)
	{
		overlay.SlotClicked += (TaskbarPress press) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.HandleTaskbarClick(press);
		};
		overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
		{
			_quickSettings.HandleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
		};
		overlay.DragHoverActivationRequested += (TaskbarSlot slot) =>
		{
			_taskbarInput.ActivateTaskbarSlot(overlay, slot);
		};
		overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => _taskbarInput.IsTaskbarAppRunning(overlay, runningSlot);
		_taskbarLayout.BindTaskbarOrdering(overlay);
		overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.ReorderTaskbarPins(fromIndex, toIndex);
		};
		overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.UnpinTaskbarSlot(unpinnedSlot);
		};
		overlay.FilesDropped += (IReadOnlyList<string> paths, int insertIndex) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.PinDroppedTaskbarApps(paths, insertIndex);
		};
		overlay.DisplayChanged += TickTaskbarGuard;
		overlay.Window.CloseRequested = () =>
		{
			Win32NativeApi.PostMessage(_islandWindows[0].Overlay.Handle, 16u, 0, 0);
		};
		if (primary)
		{
			overlay.Window.TaskbarCreated += OnTaskbarGuardChanged;
			overlay.Window.WorkAreaChanged += _taskbarWorkAreaBroker.OnWorkAreaChanged;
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
				overlay.InitializeOverlay(monitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide,
					_taskbarLayout.GetSideReservedHeight(monitor, _taskbarSide), _settings.TaskbarScale, _settings.TaskbarIconScale);
				overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
				WireOverlay(overlay, primary: false);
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
		TaskbarShellHost newHost = new TaskbarShellHost(heightPixels, _taskbarShellServices);
		newHost.ShellStateChanged += _invalidateIsland;
		newHost.TrayAppLaunchRequested += (string text) =>
		{
			_postToMainThread(() =>
			{
				_taskbarInput.LaunchTaskbarAppByName(text);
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
		Cards?.Close();
		_tray.ReleaseAllTrayHover();
		if (!keepShellHost && _networkStatusMonitor is { } monitor)
		{
			monitor.NetworkChanged -= _invalidateIsland;
			monitor.Dispose();
			_networkStatusMonitor = null;
		}
		_taskbarPreviews.DisposeTaskbarPreview();
		_taskbarLayout.StopWatchingPins();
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
		_taskbarScenes.ScenesByOverlay.Clear();
		_lastTaskbarOverlay = null;
		_taskbarFlyouts.RestoreNotificationCenterPosition();
		_primaryTaskbarOverlay?.Dispose();
		_primaryTaskbarOverlay = null;
		_resetBarPlacements();
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
		_taskbarWorkAreaBroker.Release();
		if (!_taskbarLayout.ShouldUseCustomTaskbar())
		{
			_taskbarInput.DisableTaskbarNumberKeyboardHook();
		}
		_taskbarScenes.PrimaryScene = null;
		_taskbarScenes.Inputs = null;
	}

	internal TaskbarOverlayList GetTaskbarOverlays() => new(_primaryTaskbarOverlay, _secondaryTaskbarOverlays);

	private bool NeedsTaskbarRebuild()
	{
		if (_taskbarNeedsRebuild || _taskbarLayout.ShouldUseCustomTaskbar() != (_primaryTaskbarOverlay != null))
			return true;
		return _primaryTaskbarOverlay != null &&
			(_taskbarAllMonitorsEnabled != _settings.TaskbarEveryScreen || _taskbarTopmost != _taskbarLayout.UsesIslandTaskbarStyle() ||
			 _taskbarSide != _taskbarLayout.Side || (_taskbarSide != IslandSide.Bottom && _taskbarPosition != _settings.Position) ||
			 _primaryTaskbarOverlay.TaskbarScalePercent != AppSettings.NormalizeTaskbarScale(_settings.TaskbarScale) ||
			 _primaryTaskbarOverlay.TaskbarIconScalePercent != AppSettings.NormalizeTaskbarIconScale(_settings.TaskbarIconScale));
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows.Count > 0 && _islandWindows[0].PanelController.ReduceMotion;
}
