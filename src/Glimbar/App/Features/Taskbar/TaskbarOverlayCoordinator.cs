using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using Glimbar.Core.Common;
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
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
  private readonly StartMenuService _startMenu;
	private readonly TaskbarInputCoordinator _taskbarInput;
	private readonly TaskbarOverlayHost _taskbarOverlayHost;
	// These collaborators are built later in composition and read the coordinator back lazily, so they attach after construction.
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
	private FrameLoopCoordinator _frameLoop = null!;

	private int _taskbarProgressMode;
	private double _nextBarPlacementUpdateAt;
	private int _taskbarFrameErrorCount;
	private int _taskbarPlacementErrorCount;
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
		_islandWindows = islandWindows;
    _startMenu = startMenu;
		_taskbarInput = taskbarInput;
		_taskbarOverlayHost = new TaskbarOverlayHost(
			settingsStore,
			uptimeStopwatch,
			postToMainThread,
			islandWindows,
			taskbarInput,
			InvalidateIsland,
			ResetBarPlacements);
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
		_taskbarOverlayHost.AttachCollaborators(
			quickSettings,
			taskbarLayout,
			taskbarScenes,
			taskbarPreviews,
			tray,
			taskbarFlyouts,
			cardRecorder);
	}

	internal void AttachFrameLoop(FrameLoopCoordinator frameLoop) => _frameLoop = frameLoop;

	private void InvalidateIsland() => _display.InvalidateIsland();
	private void ResetBarPlacements() => _barPlacements = null;

	private AppSettings _settings => _settingsStore.Current;
	private TaskbarSceneCoordinator TaskbarScenes => _scenes;
	private Dictionary<TaskbarOverlayController, TaskbarScene> _taskbarScenesByOverlay => TaskbarScenes.ScenesByOverlay;
	private TaskbarScene? _taskbarScene { get => TaskbarScenes.PrimaryScene; set => TaskbarScenes.PrimaryScene = value; }
	private BarInputs? _barInputs { get => TaskbarScenes.Inputs; set => TaskbarScenes.Inputs = value; }

	internal TaskbarOverlayController? PrimaryOverlay => _taskbarOverlayHost.PrimaryOverlay;
	internal TaskbarOverlayController? PrimaryContext => _taskbarOverlayHost.PrimaryContext;
	internal void OnNativeTaskbarCreated()
	{
		if (PrimaryOverlay == null && PrimaryContext != null) _taskbarOverlayHost.OnTaskbarGuardChanged();
	}
	internal MacMenuBarWindow? MacMenuBar => _taskbarOverlayHost.MacMenuBar;
	internal ThemePalette? MenuCardTheme(SKRectI slot) => MacMenuBar?.CardTheme(slot, _settings);
	internal bool TaskbarPanelHighContrast => _settings.HigherContrast == true;
	internal List<TaskbarOverlayController> SecondaryOverlays => _taskbarOverlayHost.SecondaryOverlays;
	internal Dictionary<TaskbarOverlayController, TaskbarScene> ScenesByOverlay => TaskbarScenes.ScenesByOverlay;
	internal TaskbarScene? Scene => TaskbarScenes.PrimaryScene;
	internal BarInputs? BarInputs => TaskbarScenes.Inputs;
	internal int ProgressMode => _taskbarProgressMode;
	internal TaskbarShellHost? ShellHost => _taskbarOverlayHost.ShellHost;
	internal NetworkStatusMonitor? NetworkStatusMonitor => _taskbarOverlayHost.NetworkStatusMonitor;
	internal TaskbarWorkAreaBroker WorkAreaBroker => _taskbarOverlayHost.WorkAreaBroker;
	internal TaskbarOverlayController? ActiveOverlay => _taskbarOverlayHost.ActiveOverlay;
	internal bool HasRenderedPrimaryTaskbar => _hasRenderedPrimaryTaskbar;
	internal (int X, int Y)? FlyoutPoint => _taskbarFlyoutPoint;

	internal void CheckForAdapterChange() => _taskbarOverlayHost.CheckForAdapterChange();
	internal void EnsureShellHost(nint? targetWindow = null) => _taskbarOverlayHost.EnsureShellHost(targetWindow);
	internal void ReleaseTaskbarWorkArea() => _taskbarOverlayHost.ReleaseTaskbarWorkArea();
	public void Dispose() => _taskbarOverlayHost.Dispose();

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
		_taskbarOverlayHost.BackOffAndTeardown(nowSeconds);
	}

	internal void TickTaskbarGuard(List<ScreenFacts> facts, bool refreshBounds) => _taskbarOverlayHost.TickTaskbarGuard(facts, refreshBounds);
	internal static List<ScreenFacts> CollectScreenFacts(List<MonitorInfo>? monitors = null) => TaskbarOverlayHost.CollectScreenFacts(monitors);

	internal TaskbarMenuCoordinator Menu => _taskbarMenu;

	internal TrayCardCoordinator? Cards
	{
		get => _taskbarOverlayHost.Cards;
		set => _taskbarOverlayHost.Cards = value;
	}

	internal TaskbarOverlayList GetTaskbarOverlays() => _taskbarOverlayHost.GetTaskbarOverlays();

	internal bool NeedsTaskbarOverlayFrame(double nowSeconds) =>
		HasActiveTaskbarContent() || _taskbarOverlayHost.PendingUpdate(nowSeconds) != TaskbarOverlayHost.OverlayUpdate.None;

	internal bool NeedsHiddenTaskbarPointerPoll()
	{
		foreach (var bar in GetTaskbarOverlays())
			if (bar.AutoHideEnabled && !bar.IsFullscreen() && !bar.IsVisibleOrRevealing() && !bar.HasPointerInteraction())
				return true;
		return false;
	}

	internal bool TickHiddenTaskbarFrame(double nowSeconds, bool refreshLayout)
	{
		if (PrimaryOverlay == null && PrimaryContext is { } menu)
			return !IsTaskbarOverlayVisible(menu, _display.HasForegroundFullscreenContent(), _frameLoop.ForegroundWindow);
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
			_taskbarPreviews.Controller?.DisposeIfIdle(nowSeconds);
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
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen || flyoutOnMonitor || Cards?.IsOpenOn(bar) == true;
				bar.IsTrayFlyoutOpen = ReferenceEquals(trayFlyoutBar, bar);
				bool keepBarForOverlay = Cards?.IsOpenOn(bar) == true || startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, false, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.RefreshAppBarBounds();
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				_tray.RelayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
				if (bar.IsVisibleOrRevealing()) visible = true;
			}
		}

		foreach (var bar in GetTaskbarOverlays())
		{
			bar.SetAutoHide(_settings.TaskbarAutoHideFor(bar.MonitorDevice));
			if (bar.IsVisibleOrRevealing())
			{
				visible = true;
				continue;
			}
			if (bar.IsFullscreen() || !bar.AutoHideEnabled || !_frameLoop.CursorValid)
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
			Cards?.CheckBell(nowSeconds, _settings);
			var update = _taskbarOverlayHost.PendingUpdate(nowSeconds);
			if (update == TaskbarOverlayHost.OverlayUpdate.Rescale && _taskbarOverlayHost.RescaleTaskbarOverlays())
				ApplyBarPlacements(nowSeconds);
			else if (update != TaskbarOverlayHost.OverlayUpdate.None)
				_taskbarOverlayHost.RebuildTaskbarOverlays(nowSeconds);
			if (PrimaryContext is not { } primary)
				return;
			if (!HasActiveTaskbarContent() && !TickHiddenTaskbarFrame(nowSeconds, refreshLayout))
			{
				_taskbarFrameErrorCount = 0;
				return;
			}

			bool dock = PrimaryOverlay != null;
			if (dock)
			{
				_taskbarInput.SyncTaskbarNumberKeys();
				RefreshTaskbarPinsAndScreenMode(nowSeconds);
				if (refreshLayout) RecoverTaskbarDevices();
			}
			_expectedWindows.Reconcile(nowSeconds);
			_start.TrackStartLaunch(nowSeconds);

			nint foregroundWindow = _frameLoop.ForegroundWindow;
			nint foreignForegroundWindow = _frameLoop.GetLoopForeignForegroundWindow();
			var flyout = _taskbarFlyoutPoint = dock ? _taskbarFlyouts.UpdateFlyout(nowSeconds, foregroundWindow) : null;
			bool startMenuOpen = _startMenu.IsOpen;
			bool menuOrFlyoutOpen = _taskbarMenu.IsOpen || _taskbarFlyouts.HasOpenIconFlyout() || startMenuOpen;
			if (!dock)
			{
				primary.UpdateMenuContext(IsTaskbarOverlayVisible(primary, hasVisibleIslandContent, foregroundWindow), foreignForegroundWindow);
				_tray.RelayTrayHover(primary, menuOrFlyoutOpen);
			}
			TaskbarOverlayController? trayFlyoutBar = _taskbarFlyouts.TrayFlyoutBar;
			bool previewOpen = dock && _taskbarPreviews.Controller?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = dock && HasOwnOverlayForeground();
			bool captureGlass = dock && _taskbarLayout.ShouldCaptureTaskbarGlass();
			double captureInterval = dock ? _performance.GetMotionFrameStepIntervalSeconds() : 0;
			bool onBattery = dock && _display.IsOnBatteryPower();
			diagnostics.WorkPhase(6);
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && bar.MonitorBounds.ContainsPoint(point.X, point.Y);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen || flyoutOnMonitor || Cards?.IsOpenOn(bar) == true;
				bar.IsTrayFlyoutOpen = ReferenceEquals(trayFlyoutBar, bar);
				anyWindowDirty |= bar.UpdatePointerInteraction(nowSeconds, refreshLayout, _frameLoop.CursorValid, _frameLoop.Cursor, foreignForegroundWindow, foregroundWindow);
				bool keepBarForOverlay = Cards?.IsOpenOn(bar) == true || startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, hasVisibleIslandContent, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHideFor(bar.MonitorDevice));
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
			if (HasVisibleTaskbarOverlay() || (_settings.MacMenuBar && !primary.IsFullscreen()) || menuOrFlyoutOpen ||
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
			_taskbarOverlayHost.UpdateMacMenuBar(_taskbarScene, primary, frameDeltaSeconds * animationSpeed, reduceMotion);
			foreach (var bar in GetTaskbarOverlays())
			{
				bar.ReduceMotion = reduceMotion;
				TaskbarScene? barScene = ReferenceEquals(bar, primary) ? _taskbarScene
					: _taskbarScenesByOverlay.TryGetValue(bar, out TaskbarScene? secondaryScene) ? secondaryScene : null;
				if (barScene is { } scene)
					bar.TaskbarRenderer.SetVolumeGlyphTarget(scene.Quick.Volume, scene.Quick.Muted);
				if (bar.IsVisibleOrRevealing() || bar.NeedsAnimationFrame() || bar.HasPointerInteraction())
					bar.AdvanceAnimations(frameDeltaSeconds * animationSpeed, _frameLoop.CursorValid, _frameLoop.Cursor);
			}
			if (dock)
			{
				if (sceneChanged || nowSeconds >= _nextBarPlacementUpdateAt)
					ApplyBarPlacements(nowSeconds);
				_taskbarPreviews.TickTaskbarPreview(nowSeconds, frameDeltaSeconds, flyout.HasValue, ref anyWindowDirty);
			}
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

	internal bool HasVisibleTaskbarOverlay()
	{
		foreach (var bar in GetTaskbarOverlays())
			if (bar.IsVisibleOrRevealing()) return true;
		return false;
	}

	private bool HasActiveTaskbarContent() =>
		HasVisibleTaskbarOverlay() || MacMenuBar?.IsVisible == true ||
		(_settings.MacMenuBar ? PrimaryContext?.IsFullscreen() == false : MacMenuBar != null) ||
		_taskbarMenu.IsOpen || _taskbarFlyouts.HasOpenIconFlyout() ||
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
		if (PrimaryOverlay == null || reuseLayout)
			primary.NeedsRedraw = true;
		else
		{
			primary.ApplyArrangement(primary.TaskbarRenderer.BuildArrangement(nextScene));
			if (!primary.TaskbarRenderer.MacMenuBarMode)
				_taskbarOverlayHost.ShellHost?.SetTrayIconPlacements(primary.GetTrayIconPlacements(nextScene));
		}
		// A rebuild clears the secondary scenes during teardown. All live bars share
		// the primary status and artwork. Only the app list can vary by monitor.
		foreach (var bar in _taskbarOverlayHost.SecondaryOverlays)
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
		if (_taskbarOverlayHost.PrimaryOverlay is not { } primary || _taskbarScene is not { } scene)
		{
			_taskbarOverlayHost.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
			return;
		}
		var placements = _barPlacements ??= new BarPlacementCalculator.SnapshotBuilder();
		placements.Begin();
		placements.Add(primary, scene);
		foreach (var bar in _taskbarOverlayHost.SecondaryOverlays)
		{
			if (_taskbarScenesByOverlay.TryGetValue(bar, out var barScene))
			{
				placements.Add(bar, barScene);
			}
		}
		_taskbarOverlayHost.SetMinimizeTargets(placements.Build());
	}

	internal bool UpdateTaskbarBars()
	{
		if (_taskbarOverlayHost.PrimaryOverlay is not { } primary || _taskbarScene is not { } scene)
		{
			return false;
		}
		try
		{
			bool rendered = UpdateTaskbarBarTooltip(primary, scene);
			foreach (var bar in _taskbarOverlayHost.SecondaryOverlays)
			{
				if (_taskbarScenesByOverlay.TryGetValue(bar, out var barScene))
				{
					rendered |= UpdateTaskbarBarTooltip(bar, barScene);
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
		if (bar.TaskbarRenderer.ShowAppProgress != _settings.TaskbarAppProgress)
		{
			bar.TaskbarRenderer.ShowAppProgress = _settings.TaskbarAppProgress;
			bar.NeedsRedraw = true;
		}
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
		bar.TaskbarRenderer.ToastCount = Cards?.ToastCount ?? 0;
		bar.TaskbarRenderer.FreshToast = Cards?.FreshToast ?? false;
		bar.RenderScene(scene, label);
		if (bar.WasLastFrameSkipped())
		{
			return false;
		}
		if (bar == _taskbarOverlayHost.PrimaryOverlay)
		{
			_hasRenderedPrimaryTaskbar = true;
		}
		StartupProfiler.RecordMilestoneOnce("the bar's first frame");
		return true;
	}

	internal bool NeedsTaskbarAnimationFrame()
	{
		if (MacMenuBar?.NeedsAnimationFrame == true) return true;
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.IsVisibleOrRevealing() && bar.NeedsAnimationFrame()) return true;
		return _taskbarPreviews.IsTaskbarPreviewAnimating();
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows.Count > 0 && _islandWindows[0].PanelController.ReduceMotion;

	internal void ResetTaskbarOverlays()
	{
		MacMenuBar?.RefreshCaptureExclusion();
		Cards?.RefreshMenuCaptureExclusion();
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
		bool obscuredByLocalWindow = false;
		foreach (var window in _islandWindows)
		{
			var bounds = window.Monitor.Bounds;
			if (!TaskbarOverlayVisibility.IsOnMonitor(
				(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
				(monitor.Left, monitor.Top, monitor.Right, monitor.Bottom)))
				continue;
			hasLocalWindow = true;
			var foreground = window.ForegroundWatcher.ForegroundBounds;
			obscuredByLocalWindow |= TaskbarOverlayVisibility.IsWindowObscuring(
				bar.Edge,
				(monitor.Left, monitor.Top, monitor.Right, monitor.Bottom),
				(foreground.Left, foreground.Top, foreground.Right, foreground.Bottom),
				bar.GetExpandedThicknessPixels(),
				window.IsFullscreenOrGame,
				window.ForegroundWatcher.ShouldTrackFullscreenContent(),
				window.CurrentOcclusion == Occlusion.Fullscreen);
		}

		var (inFront, kept) = _taskbarFlyouts.CheckTaskbarBarForeground(bar, foregroundWindow);
		return TaskbarOverlayVisibility.IsBarVisible(
			hasLocalWindow,
			obscuredByLocalWindow,
			inFront,
			kept,
			bar == PrimaryContext,
			hasVisibleIslandContent);
	}
}
