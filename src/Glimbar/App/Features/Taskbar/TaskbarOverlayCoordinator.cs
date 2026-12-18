using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Start;
using Glimbar.App.Features.Tray;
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
using BarInputs = Glimbar.App.BarInputs;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarOverlayCoordinator : IDisposable
{
	private const double HiddenTaskbarMaintenanceSeconds = 1.0;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _postToMainThread;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
  private readonly StartMenuService _startMenu;
	private readonly TaskbarInputCoordinator _taskbarInput;
	// These collaborators are built later in composition and read the coordinator back lazily, so they attach after construction.
	private QuickSettingsCoordinator _quickSettings = null!;
	private TaskbarLayoutCoordinator _taskbarLayout = null!;
	private TaskbarMenuCoordinator _taskbarMenu = null!;
	private TaskbarSceneCoordinator _scenes = null!;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;
	private TaskbarTooltipCoordinator _taskbarTooltips = null!;
	private TrayCoordinator _tray = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private ExpectedWindowCoordinator _expectedWindows = null!;
	private StartCoordinator _start = null!;
  private DisplayCoordinator _display = null!;
  private PerformanceDiagnosticsCoordinator _performance = null!;
  private CardRecorderCoordinator _cardRecorder = null!;
	private FrameLoopCoordinator _frameLoop = null!;

	private TaskbarOverlayController? _primaryTaskbarOverlay;
	private readonly List<TaskbarOverlayController> _secondaryTaskbarOverlays = new List<TaskbarOverlayController>();
	private int _taskbarProgressMode;
	private bool _taskbarAllMonitorsEnabled;
	private bool _taskbarTopmost;
	private IslandSide _taskbarSide = IslandSide.Bottom;
	private IslandPosition _taskbarPosition;
	private TaskbarOverlayController? _lastTaskbarOverlay;
	private TaskbarShellHost? _taskbarShellHost;
	private NetworkStatusMonitor? _networkStatusMonitor;
	private volatile bool _taskbarNeedsRebuild;
	private double _nextBarPlacementUpdateAt;
	private readonly TaskbarWorkAreaBroker _taskbarWorkAreaBroker = new TaskbarWorkAreaBroker();
	private readonly TaskbarShellServices _taskbarShellServices = new TaskbarShellServices();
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
		Stopwatch uptimeStopwatch,
		Action<Action> postToMainThread,
		IReadOnlyList<IslandWindow> islandWindows,
    StartMenuService startMenu,
		TaskbarInputCoordinator taskbarInput)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_postToMainThread = postToMainThread;
		_islandWindows = islandWindows;
    _startMenu = startMenu;
		_taskbarInput = taskbarInput;
	}

	internal void AttachCollaborators(
		QuickSettingsCoordinator quickSettings,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarMenuCoordinator taskbarMenu,
		TaskbarSceneCoordinator taskbarScenes,
		TaskbarPreviewCoordinator taskbarPreviews,
		TaskbarTooltipCoordinator taskbarTooltips,
		TrayCoordinator tray,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		ExpectedWindowCoordinator expectedWindows,
    StartCoordinator start,
    DisplayCoordinator display,
    PerformanceDiagnosticsCoordinator performance,
    CardRecorderCoordinator cardRecorder)
	{
		_quickSettings = quickSettings;
		_taskbarLayout = taskbarLayout;
		_taskbarMenu = taskbarMenu;
		_scenes = taskbarScenes;
		_taskbarPreviews = taskbarPreviews;
		_taskbarTooltips = taskbarTooltips;
		_tray = tray;
		_taskbarFlyouts = taskbarFlyouts;
		_expectedWindows = expectedWindows;
		_start = start;
    _display = display;
    _performance = performance;
    _cardRecorder = cardRecorder;
	}

	internal void AttachFrameLoop(FrameLoopCoordinator frameLoop) => _frameLoop = frameLoop;

	private void InvalidateIsland() => _display.InvalidateIsland();

	private AppSettings _settings => _settingsStore.Current;
	private TaskbarSceneCoordinator TaskbarScenes => _scenes;
	private Dictionary<TaskbarOverlayController, TaskbarScene> _taskbarScenesByOverlay => TaskbarScenes.ScenesByOverlay;
	private TaskbarScene? _taskbarScene { get => TaskbarScenes.PrimaryScene; set => TaskbarScenes.PrimaryScene = value; }
	private BarInputs? _barInputs { get => TaskbarScenes.Inputs; set => TaskbarScenes.Inputs = value; }

	internal TaskbarOverlayController? PrimaryOverlay => _primaryTaskbarOverlay;
	internal List<TaskbarOverlayController> SecondaryOverlays => _secondaryTaskbarOverlays;
	internal Dictionary<TaskbarOverlayController, TaskbarScene> ScenesByOverlay => TaskbarScenes.ScenesByOverlay;
	internal TaskbarScene? Scene => TaskbarScenes.PrimaryScene;
	internal BarInputs? BarInputs => TaskbarScenes.Inputs;
	internal int ProgressMode => _taskbarProgressMode;
	internal TaskbarShellHost? ShellHost => _taskbarShellHost;
	internal NetworkStatusMonitor? NetworkStatusMonitor => _networkStatusMonitor;
	internal TaskbarWorkAreaBroker WorkAreaBroker => _taskbarWorkAreaBroker;
	internal TaskbarOverlayController? ActiveOverlay => _lastTaskbarOverlay ?? _primaryTaskbarOverlay;
	internal bool HasRenderedPrimaryTaskbar => _hasRenderedPrimaryTaskbar;
	internal (int X, int Y)? FlyoutPoint => _taskbarFlyoutPoint;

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

	private void RebuildTaskbarOverlays(double nowSeconds)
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
			overlay.InitializeOverlay(primaryMonitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, _taskbarLayout.GetSideReservedHeight(primaryMonitor, _taskbarSide));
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
				overlay.InitializeOverlay(monitor, _settings.TaskbarAutoHide, _taskbarTopmost, _taskbarSide, _taskbarLayout.GetSideReservedHeight(monitor, _taskbarSide));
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
		newHost.ShellStateChanged += InvalidateIsland;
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
		_tray.ReleaseAllTrayHover();
		if (!keepShellHost && _networkStatusMonitor is { } monitor)
		{
			monitor.NetworkChanged -= InvalidateIsland;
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
		_taskbarScenesByOverlay.Clear();
		_lastTaskbarOverlay = null;
		_taskbarFlyouts.RestoreNotificationCenterPosition();
		_primaryTaskbarOverlay?.Dispose();
		_primaryTaskbarOverlay = null;
		_barPlacements = null;
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
		_taskbarWorkAreaBroker.Release();
		if (!_taskbarLayout.ShouldUseCustomTaskbar())
		{
			_taskbarInput.DisableTaskbarNumberKeyboardHook();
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
		nint foregroundWindow = _frameLoop.ForegroundWindow;
		NativeRect foregroundBounds = _islandWindows.Count > 0
			? _islandWindows[0].ForegroundWatcher.ForegroundBounds : default;
		bool foregroundChanged = foregroundWindow != _hiddenTaskbarForegroundWindow ||
			foregroundBounds.Left != _hiddenTaskbarForegroundBounds.Left ||
			foregroundBounds.Top != _hiddenTaskbarForegroundBounds.Top ||
			foregroundBounds.Right != _hiddenTaskbarForegroundBounds.Right ||
			foregroundBounds.Bottom != _hiddenTaskbarForegroundBounds.Bottom;
		bool startMenuOpen = _startMenu.IsOpen;
		bool startMenuChanged = startMenuOpen != _hiddenTaskbarStartMenuOpen;
		if (nowSeconds >= _nextHiddenTaskbarMaintenanceAt || foregroundChanged || startMenuChanged)
		{
			_nextHiddenTaskbarMaintenanceAt = nowSeconds + HiddenTaskbarMaintenanceSeconds;
			_hiddenTaskbarForegroundWindow = foregroundWindow;
			_hiddenTaskbarForegroundBounds = foregroundBounds;
			_hiddenTaskbarStartMenuOpen = startMenuOpen;
			_taskbarInput.SyncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			_expectedWindows.Reconcile(nowSeconds);
			_start.TrackStartLaunch(nowSeconds);

			var flyout = _taskbarFlyoutPoint = _taskbarFlyouts.UpdateFlyout(nowSeconds, foregroundWindow);
			bool menuOrFlyoutOpen = _taskbarMenu.IsOpen || _taskbarFlyouts.HasOpenIconFlyout() || startMenuOpen;
      TaskbarOverlayController? trayFlyoutBar = _taskbarFlyouts.TrayFlyoutBar;
			bool previewOpen = _taskbarPreviews.Controller?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && bar.MonitorBounds.ContainsPoint(point.X, point.Y);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
        bar.IsTrayFlyoutOpen = ReferenceEquals(trayFlyoutBar, bar);
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, false, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				_tray.RelayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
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
			if (bar.IsFullscreen() || !_settings.TaskbarAutoHide || !_frameLoop.CursorValid)
				continue;
			bar.UpdatePointerInteraction(nowSeconds, false, _frameLoop.CursorValid, _frameLoop.Cursor, _frameLoop.GetLoopForeignForegroundWindow(), foregroundWindow);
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

			_taskbarInput.SyncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			_expectedWindows.Reconcile(nowSeconds);
			_start.TrackStartLaunch(nowSeconds);

			nint foregroundWindow = _frameLoop.ForegroundWindow;
			nint foreignForegroundWindow = _frameLoop.GetLoopForeignForegroundWindow();
			var flyout = _taskbarFlyoutPoint = _taskbarFlyouts.UpdateFlyout(nowSeconds, foregroundWindow);
			bool startMenuOpen = _startMenu.IsOpen;
			bool menuOrFlyoutOpen = _taskbarMenu.IsOpen || _taskbarFlyouts.HasOpenIconFlyout() || startMenuOpen;
      TaskbarOverlayController? trayFlyoutBar = _taskbarFlyouts.TrayFlyoutBar;
			bool previewOpen = _taskbarPreviews.Controller?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			bool captureGlass = _taskbarLayout.ShouldCaptureTaskbarGlass();
			double captureInterval = _performance.GetMotionFrameStepIntervalSeconds();
			bool onBattery = _display.IsOnBatteryPower();
			diagnostics.WorkPhase(6);
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && bar.MonitorBounds.ContainsPoint(point.X, point.Y);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
        bar.IsTrayFlyoutOpen = ReferenceEquals(trayFlyoutBar, bar);
				anyWindowDirty |= bar.UpdatePointerInteraction(nowSeconds, refreshLayout, _frameLoop.CursorValid, _frameLoop.Cursor, foreignForegroundWindow, foregroundWindow);
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, hasVisibleIslandContent, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				if (bar.IsVisibleOrRevealing())
					bar.UpdateBackdropCapture(captureGlass, captureInterval, _settings.Motion, onBattery);
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				_tray.RelayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
			}
			diagnostics.WorkPhase(7);

			bool sceneChanged = false;
			BarInputs? inputs = null;
			if (HasVisibleTaskbarOverlay() || menuOrFlyoutOpen ||
			_taskbarPreviews.Controller?.IsOpenOrOnScreen() == true || _taskbarPreviews.IsTaskbarPreviewAnimating())
			{
				inputs = _scenes.UpdateBarInputs(nowSeconds, out sceneChanged);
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
					bar.AdvanceAnimations(frameDeltaSeconds * animationSpeed, _frameLoop.CursorValid, _frameLoop.Cursor);
			}
			if (sceneChanged || nowSeconds >= _nextBarPlacementUpdateAt)
				ApplyBarPlacements(nowSeconds);
			_taskbarPreviews.TickTaskbarPreview(nowSeconds, frameDeltaSeconds, flyout.HasValue, ref anyWindowDirty);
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
		HasVisibleTaskbarOverlay() || _taskbarMenu.IsOpen || _taskbarFlyouts.HasOpenIconFlyout() ||
		_taskbarPreviews.Controller?.IsOpenOrOnScreen() == true || _taskbarPreviews.IsTaskbarPreviewAnimating() ||
		_taskbarLayout.HasTaskbarPointerInteraction();

	private bool HasOwnOverlayForeground()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.ForegroundWatcher.OwnOverlayForeground)
				return true;
		}
		return false;
	}

	private bool NeedsTaskbarRebuild()
	{
		if (_taskbarNeedsRebuild || _taskbarLayout.ShouldUseCustomTaskbar() != (_primaryTaskbarOverlay != null))
			return true;
		return _primaryTaskbarOverlay != null &&
			(_taskbarAllMonitorsEnabled != _settings.TaskbarEveryScreen || _taskbarTopmost != _taskbarLayout.UsesIslandTaskbarStyle() ||
			 _taskbarSide != _taskbarLayout.Side || (_taskbarSide != IslandSide.Bottom && _taskbarPosition != _settings.Position));
	}

	private void RefreshTaskbarPinsAndScreenMode(double nowSeconds)
	{
		_taskbarLayout.RefreshTaskbarPins(nowSeconds);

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
			foreach (var window in _islandWindows)
				window.NeedsRedraw = true;
		}
	}

	private void RefreshTaskbarScenes(TaskbarOverlayController primary, BarInputs inputs)
	{
		bool reuseApps = TaskbarSceneCoordinator.CanReuseTaskbarApps(_barInputs, inputs);
			TaskbarScene nextScene = _scenes.BuildTaskbarScene(inputs);
		bool reuseLayout = TaskbarSceneCoordinator.CanReuseTaskbarLayout(_taskbarScene, nextScene);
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
				: _scenes.BuildAppsForMonitor(inputs, bar);
			var scene = _taskbarScene with { Apps = apps, Tray = Array.Empty<TrayIconState>() };
			bool reuseBarLayout = _taskbarScenesByOverlay.TryGetValue(bar, out var oldScene) && TaskbarSceneCoordinator.CanReuseTaskbarLayout(oldScene, scene);
			_taskbarScenesByOverlay[bar] = scene;
			if (reuseBarLayout)
				bar.NeedsRedraw = true;
			else
				bar.ApplyArrangement(bar.TaskbarRenderer.BuildArrangement(scene));
		}
		_taskbarFlyouts.RefreshOpenIconFlyout();
		// A failed layout should be retried with the same inputs on the next frame.
		_barInputs = inputs;
	}

	private void ApplyBarPlacements(double nowSeconds)
	{
		_nextBarPlacementUpdateAt = nowSeconds + 1.0;
		if (_primaryTaskbarOverlay == null || _taskbarScene is null)
		{
			_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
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
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(placements.Build());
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
			rendered |= _taskbarPreviews.TickTaskbarPreviewController();
			_taskbarPlacementErrorCount = 0;
			return rendered;
		}
		catch (Exception exception)
		{
			HandleTaskbarTickError("frame", exception, _uptimeStopwatch.Elapsed.TotalSeconds, ref _taskbarPlacementErrorCount);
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
		else if (bar.GetTooltipSlot() is { } slot && !_taskbarMenu.IsOpen && !_taskbarFlyouts.HasOpenIconFlyout())
		{
			if (slot.Kind != TaskbarSlotKind.Tray || !_tray.IsTrayPopupShown(bar))
			{
				label = _taskbarTooltips.GetTaskbarSlotTooltip(bar, slot, scene);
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
		return _taskbarPreviews.IsTaskbarPreviewAnimating();
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows.Count > 0 && _islandWindows[0].PanelController.ReduceMotion;

	internal void ResetTaskbarOverlays()
	{
		foreach (var bar in GetTaskbarOverlays())
		{
			bar.RefreshCaptureExclusion();
		}
		_taskbarPreviews.Controller?.ReapplyCaptureExclusion();
	}

	private bool IsTaskbarOverlayVisible(TaskbarOverlayController bar, bool hasVisibleIslandContent, nint foregroundWindow)
	{
		var monitor = bar.MonitorBounds;
		bool hasLocalWindow = false;
		foreach (var window in _islandWindows)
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

		var (inFront, kept) = _taskbarFlyouts.CheckTaskbarBarForeground(bar, foregroundWindow);
		return kept || (inFront && (bar != _primaryTaskbarOverlay || hasVisibleIslandContent));
	}

	private static bool IsWindowObscuringTaskbarBar(TaskbarOverlayController bar, NativeRect windowRect)
	{
		return global::Glimbar.Core.Common.WindowStatePredicate.IsDockedToEdge(bar.Edge, (Left: windowRect.Left, Top: windowRect.Top, Right: windowRect.Right, Bottom: windowRect.Bottom), (Left: bar.MonitorBounds.Left, Top: bar.MonitorBounds.Top, Right: bar.MonitorBounds.Right, Bottom: bar.MonitorBounds.Bottom), bar.GetExpandedThicknessPixels());
	}
}
