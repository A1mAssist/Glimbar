using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Runtime;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.UiSupport;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using BarInputs = Glimbar.App.IslandController.BarInputs;

namespace Glimbar.App.Features.Taskbar;

internal delegate BarInputs UpdateTaskbarBarInputs(double nowSeconds, out bool changed);
internal delegate void TickTaskbarPreviewHandler(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty);

internal sealed class TaskbarOverlayCoordinator : IDisposable
{
	private const double HiddenTaskbarMaintenanceSeconds = 1.0;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Func<double> _nowSeconds;
	private readonly Action _invalidateIsland;
	private readonly Action<Action> _postToMainThread;
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly Func<IslandWindow> _islandWindow;
	private readonly Func<bool> _isStartMenuOpen;
	private readonly Func<PixelPoint> _loopCursor;
	private readonly Func<bool> _loopCursorValid;
	private readonly Func<nint> _loopForegroundWindow;
	private readonly Func<nint> _getLoopForeignForegroundWindow;
	private readonly Func<bool> _isTaskbarMenuOpen;
	private readonly Func<TaskbarPreviewController?> _taskbarPreviewController;
	private readonly Func<bool> _hasOpenIconFlyout;
	private readonly Func<bool> _isOnBatteryPower;
	private readonly Func<double> _getMotionFrameStepIntervalSeconds;
	private readonly Func<AppSettings, string> _resolveEffectiveSurface;
	private readonly Func<bool> _shouldUseCustomTaskbar;
	private readonly Func<bool> _usesIslandTaskbarStyle;
	private readonly Func<IslandSide> _islandSide;
	private readonly Func<MonitorInfo, IslandSide, int> _getSideReservedHeight;
	private readonly Func<bool> _shouldCaptureTaskbarGlass;
	private readonly Func<NativeRect, (int X, int Y), bool> _rectContainsPoint;
	private readonly Func<TaskbarOverlayController, nint, (bool InFront, bool Kept)> _checkBarForeground;
	private readonly Func<nint, (int X, int Y)?> _getTaskbarFlyoutAnchor;
	private readonly Action<double, (int X, int Y)?> _updateTaskbarFlyoutExclusion;
	private readonly Action _releaseAllTrayHover;
	private readonly Action<TaskbarOverlayController, bool> _relayTrayHover;
	private readonly Func<TaskbarOverlayController, bool> _isTrayPopupShown;
	private readonly Action _disposeTaskbarPreview;
	private readonly Action _restoreNotificationCenterPosition;
	private readonly Action _applyTaskbarAutoHide;
	private readonly Action<string> _launchTaskbarAppByName;
	private readonly Action<TaskbarPress> _handleTaskbarClick;
	private readonly Action<TaskbarOverlayController, TaskbarSlot> _activateTaskbarSlot;
	private readonly Func<TaskbarOverlayController, TaskbarSlot, bool> _isTaskbarAppRunning;
	private readonly Action<TaskbarOverlayController> _bindTaskbarOrdering;
	private readonly Action<int, int> _reorderTaskbarPins;
	private readonly Action<TaskbarSlot> _unpinTaskbarSlot;
	private readonly Action<IReadOnlyList<string>, int> _pinDroppedTaskbarApps;
	private readonly Action<TaskbarOverlayController, TaskbarPress, int> _handleQuickVolumeWheel;
	private readonly Action _syncTaskbarNumberKeys;
	private readonly Func<FileSystemWatcher?> _createTaskbarPinWatcher;
	private readonly Action _disableTaskbarNumberKeyboardHook;
	private readonly Action _reconcileTaskbarPins;
	private readonly Action<double> _reconcileExpectedWindows;
	private readonly Action<double> _trackStartLaunch;
	private readonly Action _refreshOpenIconFlyout;
	private readonly Func<BarInputs, TaskbarScene> _buildTaskbarScene;
	private readonly Func<BarInputs, TaskbarOverlayController?, List<TaskbarApp>> _buildAppsForMonitor;
	private readonly UpdateTaskbarBarInputs _updateBarInputs;
	private readonly Func<TaskbarOverlayController, TaskbarSlot, TaskbarScene, string?> _getTaskbarSlotTooltip;
	private readonly Func<bool> _tickTaskbarPreviewController;
	private readonly TickTaskbarPreviewHandler _tickTaskbarPreview;
	private readonly Func<bool> _isTaskbarPreviewAnimating;
	private readonly Action _reapplyPreviewCaptureExclusion;
	private readonly Func<bool> _hasTaskbarPointerInteraction;

	private TaskbarOverlayController? _primaryTaskbarOverlay;
	private readonly List<TaskbarOverlayController> _secondaryTaskbarOverlays = new List<TaskbarOverlayController>();
	private readonly Dictionary<TaskbarOverlayController, TaskbarScene> _taskbarScenesByOverlay = new Dictionary<TaskbarOverlayController, TaskbarScene>();
	private int _taskbarProgressMode;
	private bool _taskbarAllMonitorsEnabled;
	private bool _taskbarTopmost;
	private IslandSide _taskbarSide = IslandSide.Bottom;
	private IslandPosition _taskbarPosition;
	private TaskbarOverlayController? _lastTaskbarOverlay;
	private TaskbarShellHost? _taskbarShellHost;
	private NetworkStatusMonitor? _networkStatusMonitor;
	private volatile bool _taskbarNeedsRebuild;
	private FileSystemWatcher? _taskbarPinWatcher;
	private bool _taskbarPinsDirty = true;
	private double _nextTaskbarPinCheckAt;
	private TaskbarScene? _taskbarScene;
	private BarInputs? _barInputs;
	private double _nextBarPlacementUpdateAt;
	private readonly TaskbarWorkAreaBroker _taskbarWorkAreaBroker = new TaskbarWorkAreaBroker();
	private int _taskbarFrameErrorCount;
	private int _taskbarPlacementErrorCount;
	private double _nextTaskbarRebuildAt;
	private readonly ScreenLayoutCache _taskbarScreenFacts = new ScreenLayoutCache();
	private double _lastTaskbarGuardTick = double.NegativeInfinity;
	private int _taskbarGuardChangeCount;
	private nint _lastTaskbarGuardHandle;
	private TaskbarShellHost? _retiredTaskbarShellHost;
	private bool _hasRenderedPrimaryTaskbar;
	private (int X, int Y)? _taskbarFlyoutPoint;
	private double _nextHiddenTaskbarMaintenanceAt;
	private nint _hiddenTaskbarForegroundWindow;
	private NativeRect _hiddenTaskbarForegroundBounds;
	private bool _hiddenTaskbarStartMenuOpen;
	private BarPlacementCalculator.SnapshotBuilder? _barPlacements;

	internal TaskbarOverlayCoordinator(
		RuntimeSettingsStore settingsStore,
		Func<double> nowSeconds,
		Action invalidateIsland,
		Action<Action> postToMainThread,
		Func<IReadOnlyList<IslandWindow>> islandWindows,
		Func<IslandWindow> islandWindow,
		Func<bool> isStartMenuOpen,
		Func<PixelPoint> loopCursor,
		Func<bool> loopCursorValid,
		Func<nint> loopForegroundWindow,
		Func<nint> getLoopForeignForegroundWindow,
		Func<bool> isTaskbarMenuOpen,
		Func<TaskbarPreviewController?> taskbarPreviewController,
		Func<bool> hasOpenIconFlyout,
		Func<bool> isOnBatteryPower,
		Func<double> getMotionFrameStepIntervalSeconds,
		Func<AppSettings, string> resolveEffectiveSurface,
		Func<bool> shouldUseCustomTaskbar,
		Func<bool> usesIslandTaskbarStyle,
		Func<IslandSide> islandSide,
		Func<MonitorInfo, IslandSide, int> getSideReservedHeight,
		Func<bool> shouldCaptureTaskbarGlass,
		Func<NativeRect, (int X, int Y), bool> rectContainsPoint,
		Func<TaskbarOverlayController, nint, (bool InFront, bool Kept)> checkBarForeground,
		Func<nint, (int X, int Y)?> getTaskbarFlyoutAnchor,
		Action<double, (int X, int Y)?> updateTaskbarFlyoutExclusion,
		Action releaseAllTrayHover,
		Action<TaskbarOverlayController, bool> relayTrayHover,
		Func<TaskbarOverlayController, bool> isTrayPopupShown,
		Action disposeTaskbarPreview,
		Action restoreNotificationCenterPosition,
		Action applyTaskbarAutoHide,
		Action<string> launchTaskbarAppByName,
		Action<TaskbarPress> handleTaskbarClick,
		Action<TaskbarOverlayController, TaskbarSlot> activateTaskbarSlot,
		Func<TaskbarOverlayController, TaskbarSlot, bool> isTaskbarAppRunning,
		Action<TaskbarOverlayController> bindTaskbarOrdering,
		Action<int, int> reorderTaskbarPins,
		Action<TaskbarSlot> unpinTaskbarSlot,
		Action<IReadOnlyList<string>, int> pinDroppedTaskbarApps,
		Action<TaskbarOverlayController, TaskbarPress, int> handleQuickVolumeWheel,
		Action syncTaskbarNumberKeys,
		Func<FileSystemWatcher?> createTaskbarPinWatcher,
		Action disableTaskbarNumberKeyboardHook,
		Action reconcileTaskbarPins,
		Action<double> reconcileExpectedWindows,
		Action<double> trackStartLaunch,
		Action refreshOpenIconFlyout,
		Func<BarInputs, TaskbarScene> buildTaskbarScene,
		Func<BarInputs, TaskbarOverlayController?, List<TaskbarApp>> buildAppsForMonitor,
		UpdateTaskbarBarInputs updateBarInputs,
		Func<TaskbarOverlayController, TaskbarSlot, TaskbarScene, string?> getTaskbarSlotTooltip,
		Func<bool> tickTaskbarPreviewController,
		TickTaskbarPreviewHandler tickTaskbarPreview,
		Func<bool> isTaskbarPreviewAnimating,
		Action reapplyPreviewCaptureExclusion,
		Func<bool> hasTaskbarPointerInteraction)
	{
		_settingsStore = settingsStore;
		_nowSeconds = nowSeconds;
		_invalidateIsland = invalidateIsland;
		_postToMainThread = postToMainThread;
		_islandWindows = islandWindows;
		_islandWindow = islandWindow;
		_isStartMenuOpen = isStartMenuOpen;
		_loopCursor = loopCursor;
		_loopCursorValid = loopCursorValid;
		_loopForegroundWindow = loopForegroundWindow;
		_getLoopForeignForegroundWindow = getLoopForeignForegroundWindow;
		_isTaskbarMenuOpen = isTaskbarMenuOpen;
		_taskbarPreviewController = taskbarPreviewController;
		_hasOpenIconFlyout = hasOpenIconFlyout;
		_isOnBatteryPower = isOnBatteryPower;
		_getMotionFrameStepIntervalSeconds = getMotionFrameStepIntervalSeconds;
		_resolveEffectiveSurface = resolveEffectiveSurface;
		_shouldUseCustomTaskbar = shouldUseCustomTaskbar;
		_usesIslandTaskbarStyle = usesIslandTaskbarStyle;
		_islandSide = islandSide;
		_getSideReservedHeight = getSideReservedHeight;
		_shouldCaptureTaskbarGlass = shouldCaptureTaskbarGlass;
		_rectContainsPoint = rectContainsPoint;
		_checkBarForeground = checkBarForeground;
		_getTaskbarFlyoutAnchor = getTaskbarFlyoutAnchor;
		_updateTaskbarFlyoutExclusion = updateTaskbarFlyoutExclusion;
		_releaseAllTrayHover = releaseAllTrayHover;
		_relayTrayHover = relayTrayHover;
		_isTrayPopupShown = isTrayPopupShown;
		_disposeTaskbarPreview = disposeTaskbarPreview;
		_restoreNotificationCenterPosition = restoreNotificationCenterPosition;
		_applyTaskbarAutoHide = applyTaskbarAutoHide;
		_launchTaskbarAppByName = launchTaskbarAppByName;
		_handleTaskbarClick = handleTaskbarClick;
		_activateTaskbarSlot = activateTaskbarSlot;
		_isTaskbarAppRunning = isTaskbarAppRunning;
		_bindTaskbarOrdering = bindTaskbarOrdering;
		_reorderTaskbarPins = reorderTaskbarPins;
		_unpinTaskbarSlot = unpinTaskbarSlot;
		_pinDroppedTaskbarApps = pinDroppedTaskbarApps;
		_handleQuickVolumeWheel = handleQuickVolumeWheel;
		_syncTaskbarNumberKeys = syncTaskbarNumberKeys;
		_createTaskbarPinWatcher = createTaskbarPinWatcher;
		_disableTaskbarNumberKeyboardHook = disableTaskbarNumberKeyboardHook;
		_reconcileTaskbarPins = reconcileTaskbarPins;
		_reconcileExpectedWindows = reconcileExpectedWindows;
		_trackStartLaunch = trackStartLaunch;
		_refreshOpenIconFlyout = refreshOpenIconFlyout;
		_buildTaskbarScene = buildTaskbarScene;
		_buildAppsForMonitor = buildAppsForMonitor;
		_updateBarInputs = updateBarInputs;
		_getTaskbarSlotTooltip = getTaskbarSlotTooltip;
		_tickTaskbarPreviewController = tickTaskbarPreviewController;
		_tickTaskbarPreview = tickTaskbarPreview;
		_isTaskbarPreviewAnimating = isTaskbarPreviewAnimating;
		_reapplyPreviewCaptureExclusion = reapplyPreviewCaptureExclusion;
		_hasTaskbarPointerInteraction = hasTaskbarPointerInteraction;
	}

	private AppSettings _settings => _settingsStore.Current;

	internal TaskbarOverlayController? PrimaryOverlay => _primaryTaskbarOverlay;
	internal List<TaskbarOverlayController> SecondaryOverlays => _secondaryTaskbarOverlays;
	internal Dictionary<TaskbarOverlayController, TaskbarScene> ScenesByOverlay => _taskbarScenesByOverlay;
	internal TaskbarScene? Scene => _taskbarScene;
	internal BarInputs? BarInputs => _barInputs;
	internal int ProgressMode => _taskbarProgressMode;
	internal TaskbarShellHost? ShellHost => _taskbarShellHost;
	internal NetworkStatusMonitor? NetworkStatusMonitor => _networkStatusMonitor;
	internal TaskbarWorkAreaBroker WorkAreaBroker => _taskbarWorkAreaBroker;
	internal TaskbarOverlayController? ActiveOverlay => _lastTaskbarOverlay ?? _primaryTaskbarOverlay;
	internal bool HasRenderedPrimaryTaskbar => _hasRenderedPrimaryTaskbar;
	internal (int X, int Y)? FlyoutPoint => _taskbarFlyoutPoint;
	internal bool PinsDirty
	{
		get => Volatile.Read(ref _taskbarPinsDirty);
		set => Volatile.Write(ref _taskbarPinsDirty, value);
	}

	public void Dispose()
	{
		TeardownTaskbarOverlays(false);
		DisposeRetiredShellHost();
	}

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
		double totalSeconds = _nowSeconds();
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

	private void RebuildTaskbarOverlays(double nowSeconds)
	{
		_taskbarNeedsRebuild = false;
		_taskbarScreenFacts.Capture(CollectScreenFacts());
		bool enabled = _shouldUseCustomTaskbar();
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
			_taskbarTopmost = _usesIslandTaskbarStyle();
			_taskbarSide = _islandSide();
			_taskbarPosition = _settings.Position;
			overlay.InitializeOverlay(primaryMonitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, _getSideReservedHeight(primaryMonitor, _taskbarSide));
			overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(_resolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
			overlay.SlotClicked += (TaskbarPress press) =>
			{
				_lastTaskbarOverlay = overlay;
				_handleTaskbarClick(press);
			};
			overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
			{
				_handleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
			};
			overlay.DragHoverActivationRequested += (TaskbarSlot hoveredSlot) =>
			{
				_activateTaskbarSlot(overlay, hoveredSlot);
			};
			overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => _isTaskbarAppRunning(overlay, runningSlot);
			_bindTaskbarOrdering(overlay);
			overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
			{
				_lastTaskbarOverlay = overlay;
				_reorderTaskbarPins(fromIndex, toIndex);
			};
			overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
			{
				_lastTaskbarOverlay = overlay;
				_unpinTaskbarSlot(unpinnedSlot);
			};
			overlay.FilesDropped += (IReadOnlyList<string> paths, int insertIndex) =>
			{
				_lastTaskbarOverlay = overlay;
				_pinDroppedTaskbarApps(paths, insertIndex);
			};
			overlay.DisplayChanged += TickTaskbarGuard;
			overlay.Window.CloseRequested = () =>
			{
				Win32NativeApi.PostMessage(_islandWindow().Overlay.Handle, 16u, 0, 0);
			};
			overlay.Window.TaskbarCreated += OnTaskbarGuardChanged;
			overlay.Window.WorkAreaChanged += _taskbarWorkAreaBroker.OnWorkAreaChanged;
			_lastTaskbarGuardHandle = TaskbarGuard.GetPrimaryTaskbarHandle();
			_primaryTaskbarOverlay = overlay;
			_syncTaskbarNumberKeys();
			_taskbarAllMonitorsEnabled = _settings.TaskbarEveryScreen;
			if (_taskbarAllMonitorsEnabled)
			{
				CreateSecondaryTaskbarBars();
			}
			_taskbarPinWatcher = _createTaskbarPinWatcher();
			PinsDirty = true;
			_applyTaskbarAutoHide();
			overlay.RefreshAppBar();
			if (_networkStatusMonitor == null)
			{
				_networkStatusMonitor = new NetworkStatusMonitor();
				_networkStatusMonitor.NetworkChanged += _invalidateIsland;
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
				overlay.InitializeOverlay(monitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, _getSideReservedHeight(monitor, _taskbarSide));
				overlay.TaskbarRenderer.Theme = ThemePalette.Resolve(_resolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
				overlay.SlotClicked += (TaskbarPress press) =>
				{
					_lastTaskbarOverlay = overlay;
					_handleTaskbarClick(press);
				};
				overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
				{
					_handleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
				};
				overlay.DragHoverActivationRequested += (TaskbarSlot clickedSlot) =>
				{
					_activateTaskbarSlot(overlay, clickedSlot);
				};
				overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => _isTaskbarAppRunning(overlay, runningSlot);
				_bindTaskbarOrdering(overlay);
				overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
				{
					_lastTaskbarOverlay = overlay;
					_reorderTaskbarPins(fromIndex, toIndex);
				};
				overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
				{
					_lastTaskbarOverlay = overlay;
					_unpinTaskbarSlot(unpinnedSlot);
				};
				overlay.FilesDropped += (IReadOnlyList<string> items, int insertIndex) =>
				{
					_lastTaskbarOverlay = overlay;
					_pinDroppedTaskbarApps(items, insertIndex);
				};
				overlay.DisplayChanged += TickTaskbarGuard;
				overlay.Window.CloseRequested = () =>
				{
					Win32NativeApi.PostMessage(_islandWindow().Overlay.Handle, 16u, 0, 0);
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
			_nextTaskbarRebuildAt = _nowSeconds() + 2.0;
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
		newHost.ShellStateChanged += _invalidateIsland;
		newHost.TrayAppLaunchRequested += (string text) =>
		{
			_postToMainThread(() =>
			{
				_launchTaskbarAppByName(text);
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
		_releaseAllTrayHover();
		if (!keepShellHost && _networkStatusMonitor is { } monitor)
		{
			monitor.NetworkChanged -= _invalidateIsland;
			monitor.Dispose();
			_networkStatusMonitor = null;
		}
		_disposeTaskbarPreview();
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
		_restoreNotificationCenterPosition();
		_primaryTaskbarOverlay?.Dispose();
		_primaryTaskbarOverlay = null;
		_barPlacements = null;
		BarPlacementCalculator.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
		_taskbarWorkAreaBroker.Release();
		if (!_shouldUseCustomTaskbar())
		{
			_disableTaskbarNumberKeyboardHook();
		}
		_taskbarScene = null;
		_barInputs = null;
	}

	private OverlayList GetTaskbarOverlays() => new(_primaryTaskbarOverlay, _secondaryTaskbarOverlays);

	private readonly struct OverlayList(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
	{
		public int Count => secondary.Count + (primary != null ? 1 : 0);
		public Enumerator GetEnumerator() => new(primary, secondary);
		public bool Contains(TaskbarOverlayController overlay) =>
			ReferenceEquals(overlay, primary) || secondary.Contains(overlay);
		public struct Enumerator
		{
			private readonly TaskbarOverlayController? _primary;
			private readonly List<TaskbarOverlayController> _secondary;
			private int _secondaryIndex;
			private bool _primaryPending;
			internal Enumerator(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
			{
				_primary = primary; _secondary = secondary; _secondaryIndex = -1; _primaryPending = primary != null;
			}
			public TaskbarOverlayController Current => _secondaryIndex < 0 ? _primary! : _secondary[_secondaryIndex];
			public bool MoveNext()
			{
				if (_primaryPending) { _primaryPending = false; return true; }
				return ++_secondaryIndex < _secondary.Count;
			}
		}
	}

	internal bool HasTaskbarOverlayWork(double nowSeconds) =>
		_primaryTaskbarOverlay != null || (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild());

	internal bool NeedsTaskbarOverlayFrame(double nowSeconds) =>
		HasActiveTaskbarContent() || (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild());

	internal bool NeedsHiddenTaskbarPointerPoll()
	{
		if (!_settings.TaskbarAutoHide)
			return false;
		foreach (var bar in GetTaskbarOverlays())
			if (!bar.IsFullscreen() && !bar.IsVisibleOrRevealing() && !bar.HasPointerInteraction())
				return true;
		return false;
	}

	internal bool TickHiddenTaskbarFrame(double nowSeconds, bool refreshLayout)
	{
		bool visible = false;
		nint foregroundWindow = _loopForegroundWindow();
		NativeRect foregroundBounds = _islandWindows().Count > 0
			? _islandWindow().ForegroundWatcher.ForegroundBounds : default;
		bool foregroundChanged = foregroundWindow != _hiddenTaskbarForegroundWindow ||
			foregroundBounds.Left != _hiddenTaskbarForegroundBounds.Left ||
			foregroundBounds.Top != _hiddenTaskbarForegroundBounds.Top ||
			foregroundBounds.Right != _hiddenTaskbarForegroundBounds.Right ||
			foregroundBounds.Bottom != _hiddenTaskbarForegroundBounds.Bottom;
		bool startMenuOpen = _isStartMenuOpen();
		bool startMenuChanged = startMenuOpen != _hiddenTaskbarStartMenuOpen;
		if (nowSeconds >= _nextHiddenTaskbarMaintenanceAt || foregroundChanged || startMenuChanged)
		{
			_nextHiddenTaskbarMaintenanceAt = nowSeconds + HiddenTaskbarMaintenanceSeconds;
			_hiddenTaskbarForegroundWindow = foregroundWindow;
			_hiddenTaskbarForegroundBounds = foregroundBounds;
			_hiddenTaskbarStartMenuOpen = startMenuOpen;
			_syncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			_reconcileExpectedWindows(nowSeconds);
			_trackStartLaunch(nowSeconds);

			var flyout = _taskbarFlyoutPoint = _getTaskbarFlyoutAnchor(foregroundWindow);
			_updateTaskbarFlyoutExclusion(nowSeconds, flyout);
			bool menuOrFlyoutOpen = _isTaskbarMenuOpen() || _hasOpenIconFlyout() || startMenuOpen;
			bool previewOpen = _taskbarPreviewController()?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && _rectContainsPoint(bar.MonitorBounds, point);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, false, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				_relayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
				if (bar.IsVisibleOrRevealing()) visible = true;
			}
		}

		foreach (var bar in GetTaskbarOverlays())
		{
			if (bar.IsVisibleOrRevealing())
			{
				visible = true;
				continue;
			}
			if (bar.IsFullscreen() || !_settings.TaskbarAutoHide || !_loopCursorValid())
				continue;
			bar.UpdatePointerInteraction(nowSeconds, false, _loopCursorValid(), _loopCursor(), _getLoopForeignForegroundWindow(), foregroundWindow);
			if (bar.IsVisibleOrRevealing() || bar.HasPointerInteraction())
				visible = true;
		}
		return visible;
	}

	internal void TickTaskbarFrame(double nowSeconds, float frameDeltaSeconds, bool refreshLayout, bool hasVisibleIslandContent, ref bool anyWindowDirty, LoopDiagnosticsTracker diagnostics)
	{
		try
		{
			if (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild())
				RebuildTaskbarOverlays(nowSeconds);
			if (_primaryTaskbarOverlay is not { } primary)
				return;
			if (!HasActiveTaskbarContent() && !TickHiddenTaskbarFrame(nowSeconds, refreshLayout))
			{
				_taskbarFrameErrorCount = 0;
				return;
			}

			_syncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			_reconcileExpectedWindows(nowSeconds);
			_trackStartLaunch(nowSeconds);

			nint foregroundWindow = _loopForegroundWindow();
			nint foreignForegroundWindow = _getLoopForeignForegroundWindow();
			var flyout = _taskbarFlyoutPoint = _getTaskbarFlyoutAnchor(foregroundWindow);
			_updateTaskbarFlyoutExclusion(nowSeconds, flyout);
			bool startMenuOpen = _isStartMenuOpen();
			bool menuOrFlyoutOpen = _isTaskbarMenuOpen() || _hasOpenIconFlyout() || startMenuOpen;
			bool previewOpen = _taskbarPreviewController()?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			bool captureGlass = _shouldCaptureTaskbarGlass();
			double captureInterval = _getMotionFrameStepIntervalSeconds();
			bool onBattery = _isOnBatteryPower();
			diagnostics.WorkPhase(6);
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && _rectContainsPoint(bar.MonitorBounds, point);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
				anyWindowDirty |= bar.UpdatePointerInteraction(nowSeconds, refreshLayout, _loopCursorValid(), _loopCursor(), foreignForegroundWindow, foregroundWindow);
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, hasVisibleIslandContent, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				if (bar.IsVisibleOrRevealing())
					bar.UpdateBackdropCapture(captureGlass, captureInterval, _settings.Motion, onBattery);
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				_relayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
			}
			diagnostics.WorkPhase(7);

			bool sceneChanged = false;
			BarInputs? inputs = null;
			if (HasVisibleTaskbarOverlay() || menuOrFlyoutOpen ||
				_taskbarPreviewController()?.IsOpenOrOnScreen() == true || _isTaskbarPreviewAnimating())
			{
				inputs = _updateBarInputs(nowSeconds, out sceneChanged);
			}
			diagnostics.WorkPhase(22);
			if (sceneChanged && inputs is not null)
				RefreshTaskbarScenes(primary, inputs);
			diagnostics.WorkPhase(8);

			bool reduceMotion = ShouldReduceTaskbarMotion();
			float animationSpeed = global::Glimbar.Core.Media.Lyrics.AnimationSpeed.GetMultiplier(_settings.AnimationSpeed);
			foreach (var bar in GetTaskbarOverlays())
			{
				bar.ReduceMotion = reduceMotion;
				if (bar.IsVisibleOrRevealing() || bar.NeedsAnimationFrame() || bar.HasPointerInteraction())
					bar.AdvanceAnimations(frameDeltaSeconds * animationSpeed, _loopCursorValid(), _loopCursor());
			}
			if (sceneChanged || nowSeconds >= _nextBarPlacementUpdateAt)
				ApplyBarPlacements(nowSeconds);
			_tickTaskbarPreview(nowSeconds, frameDeltaSeconds, flyout.HasValue, ref anyWindowDirty);
			diagnostics.WorkPhase(9);
			_taskbarFrameErrorCount = 0;
		}
		catch (Exception exception)
		{
			// An interrupted multi-monitor layout may have published only some of the scenes.
			_barInputs = null;
			HandleTaskbarTickError("pass", exception, nowSeconds, ref _taskbarFrameErrorCount);
		}
	}

	private bool HasVisibleTaskbarOverlay()
	{
		foreach (var bar in GetTaskbarOverlays())
			if (bar.IsVisibleOrRevealing()) return true;
		return false;
	}

	private bool HasActiveTaskbarContent() =>
		HasVisibleTaskbarOverlay() || _isTaskbarMenuOpen() || _hasOpenIconFlyout() ||
		_taskbarPreviewController()?.IsOpenOrOnScreen() == true || _isTaskbarPreviewAnimating() ||
		_hasTaskbarPointerInteraction();

	private bool HasOwnOverlayForeground()
	{
		foreach (IslandWindow window in _islandWindows())
		{
			if (window.ForegroundWatcher.OwnOverlayForeground)
				return true;
		}
		return false;
	}

	private bool NeedsTaskbarRebuild()
	{
		if (_taskbarNeedsRebuild || _shouldUseCustomTaskbar() != (_primaryTaskbarOverlay != null))
			return true;
		return _primaryTaskbarOverlay != null &&
			(_taskbarAllMonitorsEnabled != _settings.TaskbarEveryScreen || _taskbarTopmost != _usesIslandTaskbarStyle() ||
			 _taskbarSide != _islandSide() || (_taskbarSide != IslandSide.Bottom && _taskbarPosition != _settings.Position));
	}

	private void RefreshTaskbarPinsAndScreenMode(double nowSeconds)
	{
		if (nowSeconds >= _nextTaskbarPinCheckAt)
		{
			_nextTaskbarPinCheckAt = nowSeconds + 5;
			if (TaskbarPinStore.HasPinsChanged())
				PinsDirty = true;
		}
		if (PinsDirty)
			_reconcileTaskbarPins();

		int mode = _settings.TaskbarAppsOnOwnScreen ? TaskProgressVisibility.OwnScreenOnly : TaskProgressVisibility.AllScreens;
		if (_taskbarProgressMode != mode)
		{
			_taskbarProgressMode = mode;
			_barInputs = null;
		}
	}

	private void RecoverTaskbarDevices()
	{
		foreach (var bar in GetTaskbarOverlays())
		{
			if (!bar.TryRecoverLostDevice()) continue;
			foreach (var window in _islandWindows())
				window.NeedsRedraw = true;
		}
	}

	private void RefreshTaskbarScenes(TaskbarOverlayController primary, BarInputs inputs)
	{
		bool reuseApps = IslandController.CanReuseTaskbarApps(_barInputs, inputs);
		TaskbarScene nextScene = _buildTaskbarScene(inputs);
		bool reuseLayout = IslandController.CanReuseTaskbarLayout(_taskbarScene, nextScene);
		_taskbarScene = nextScene;
		if (reuseLayout)
			primary.NeedsRedraw = true;
		else
		{
			primary.ApplyArrangement(primary.TaskbarRenderer.BuildArrangement(nextScene));
			_taskbarShellHost?.SetTrayIconPlacements(primary.GetTrayIconPlacements(nextScene));
		}
		// A rebuild clears the secondary scenes during teardown. All live bars share
		// the primary status and artwork. Only the app list can vary by monitor.
		foreach (var bar in _secondaryTaskbarOverlays)
		{
			var apps = _taskbarProgressMode == TaskProgressVisibility.AllScreens ? _taskbarScene.Apps
				: reuseApps && _taskbarScenesByOverlay.TryGetValue(bar, out var previous) ? previous.Apps
				: _buildAppsForMonitor(inputs, bar);
			var scene = _taskbarScene with { Apps = apps, Tray = Array.Empty<TrayIconState>() };
			bool reuseBarLayout = _taskbarScenesByOverlay.TryGetValue(bar, out var oldScene) && IslandController.CanReuseTaskbarLayout(oldScene, scene);
			_taskbarScenesByOverlay[bar] = scene;
			if (reuseBarLayout)
				bar.NeedsRedraw = true;
			else
				bar.ApplyArrangement(bar.TaskbarRenderer.BuildArrangement(scene));
		}
		_refreshOpenIconFlyout();
		// A failed layout should be retried with the same inputs on the next frame.
		_barInputs = inputs;
	}

	private void ApplyBarPlacements(double nowSeconds)
	{
		_nextBarPlacementUpdateAt = nowSeconds + 1.0;
		if (_primaryTaskbarOverlay == null || _taskbarScene is null)
		{
			BarPlacementCalculator.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
			return;
		}
		var placements = _barPlacements ??= new BarPlacementCalculator.SnapshotBuilder();
		placements.Begin();
		placements.Add(_primaryTaskbarOverlay, _taskbarScene);
		foreach (var bar in _secondaryTaskbarOverlays)
		{
			if (_taskbarScenesByOverlay.TryGetValue(bar, out var scene))
			{
				placements.Add(bar, scene);
			}
		}
		BarPlacementCalculator.SetMinimizeTargets(placements.Build());
	}

	internal bool UpdateTaskbarBars()
	{
		if (_primaryTaskbarOverlay == null || _taskbarScene is null)
		{
			return false;
		}
		try
		{
			bool rendered = UpdateTaskbarBarTooltip(_primaryTaskbarOverlay, _taskbarScene);
			foreach (var bar in _secondaryTaskbarOverlays)
			{
				if (_taskbarScenesByOverlay.TryGetValue(bar, out var scene))
				{
					rendered |= UpdateTaskbarBarTooltip(bar, scene);
				}
			}
			rendered |= _tickTaskbarPreviewController();
			_taskbarPlacementErrorCount = 0;
			return rendered;
		}
		catch (Exception exception)
		{
			HandleTaskbarTickError("frame", exception, _nowSeconds(), ref _taskbarPlacementErrorCount);
			return false;
		}
	}

	private bool UpdateTaskbarBarTooltip(TaskbarOverlayController bar, TaskbarScene scene)
	{
		if (!bar.IsVisibleOrRevealing() || (!bar.NeedsRedraw && !bar.NeedsAnimationFrame()))
		{
			return false;
		}
		string? label = null;
		if (bar.IsPullingPinOffBar()) label = GlimbarLocalization.Translate("Unpin from taskbar");
		else if (bar.IsDraggingFiles()) label = GlimbarLocalization.Translate("Pin to taskbar");
		else if (bar.GetTooltipSlot() is { } slot && !_isTaskbarMenuOpen() && !_hasOpenIconFlyout())
		{
			if (slot.Kind != TaskbarSlotKind.Tray || !_isTrayPopupShown(bar))
			{
				label = _getTaskbarSlotTooltip(bar, slot, scene);
			}
		}
		bar.RenderScene(scene, label);
		if (bar.WasLastFrameSkipped())
		{
			return false;
		}
		if (bar == _primaryTaskbarOverlay)
		{
			_hasRenderedPrimaryTaskbar = true;
		}
		StartupProfiler.RecordMilestoneOnce("the bar's first frame");
		return true;
	}

	internal bool NeedsTaskbarAnimationFrame()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.NeedsAnimationFrame()) return true;
		return _isTaskbarPreviewAnimating();
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows().Count > 0 && _islandWindow().PanelController.ReduceMotion;

	internal void ResetTaskbarOverlays()
	{
		foreach (var bar in GetTaskbarOverlays())
		{
			bar.RefreshCaptureExclusion();
		}
		_reapplyPreviewCaptureExclusion();
	}

	private bool IsTaskbarOverlayVisible(TaskbarOverlayController bar, bool hasVisibleIslandContent, nint foregroundWindow)
	{
		var monitor = bar.MonitorBounds;
		bool hasLocalWindow = false;
		foreach (var window in _islandWindows())
		{
			var bounds = window.Monitor.Bounds;
			if (bounds.Left != monitor.Left || bounds.Top != monitor.Top || bounds.Right != monitor.Right || bounds.Bottom != monitor.Bottom)
				continue;
			hasLocalWindow = true;
			if (window.IsFullscreenOrGame && window.ForegroundWatcher.ShouldTrackFullscreenContent() &&
				(window.CurrentOcclusion == Occlusion.Fullscreen || IsWindowObscuringTaskbarBar(bar, window.ForegroundWatcher.ForegroundBounds)))
				return true;
		}
		if (hasLocalWindow) return false;

		var (inFront, kept) = _checkBarForeground(bar, foregroundWindow);
		return kept || (inFront && (bar != _primaryTaskbarOverlay || hasVisibleIslandContent));
	}

	private static bool IsWindowObscuringTaskbarBar(TaskbarOverlayController bar, NativeRect windowRect)
	{
		return global::Glimbar.Core.Common.WindowStatePredicate.IsDockedToEdge(bar.Edge, (Left: windowRect.Left, Top: windowRect.Top, Right: windowRect.Right, Bottom: windowRect.Bottom), (Left: bar.MonitorBounds.Left, Top: bar.MonitorBounds.Top, Right: bar.MonitorBounds.Right, Bottom: bar.MonitorBounds.Bottom), bar.GetExpandedThicknessPixels());
	}
}
