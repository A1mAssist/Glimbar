using System;
using System.Linq;
using Glimbar.App.Features.Diagnostics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const double HiddenTaskbarMaintenanceSeconds = 1.0;
	private double _nextHiddenTaskbarMaintenanceAt;
	private nint _hiddenTaskbarForegroundWindow;
	private NativeRect _hiddenTaskbarForegroundBounds;
	private bool _hiddenTaskbarStartMenuOpen;

	private bool HasVisibleTaskbarOverlay()
	{
		foreach (var bar in GetTaskbarOverlays())
			if (bar.IsVisibleOrRevealing()) return true;
		return false;
	}

	private bool HasActiveTaskbarContent() =>
		HasVisibleTaskbarOverlay() || _taskbarMenuOpen || HasOpenIconFlyout() ||
		_taskbarPreviewController?.IsOpenOrOnScreen() == true || IsTaskbarPreviewAnimating() ||
		HasTaskbarPointerInteraction();

	private bool HasTaskbarOverlayWork(double nowSeconds) =>
		_primaryTaskbarOverlay != null || (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild());

	private bool NeedsTaskbarOverlayFrame(double nowSeconds) =>
		HasActiveTaskbarContent() || (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild());

	private bool NeedsHiddenTaskbarPointerPoll()
	{
		if (!_settings.TaskbarAutoHide)
			return false;
		foreach (var bar in GetTaskbarOverlays())
			if (!bar.IsFullscreen() && !bar.IsVisibleOrRevealing() && !bar.HasPointerInteraction())
				return true;
		return false;
	}

	private bool TickHiddenTaskbarFrame(double nowSeconds, bool refreshLayout)
	{
		bool visible = false;
		nint foregroundWindow = _loopForegroundWindow;
		NativeRect foregroundBounds = _islandWindows.Count > 0
			? IslandWindow.ForegroundWatcher.ForegroundBounds : default;
		bool foregroundChanged = foregroundWindow != _hiddenTaskbarForegroundWindow ||
			foregroundBounds.Left != _hiddenTaskbarForegroundBounds.Left ||
			foregroundBounds.Top != _hiddenTaskbarForegroundBounds.Top ||
			foregroundBounds.Right != _hiddenTaskbarForegroundBounds.Right ||
			foregroundBounds.Bottom != _hiddenTaskbarForegroundBounds.Bottom;
		bool startMenuOpen = WindowServices.StartMenu.IsOpen;
		bool startMenuChanged = startMenuOpen != _hiddenTaskbarStartMenuOpen;
		if (nowSeconds >= _nextHiddenTaskbarMaintenanceAt || foregroundChanged || startMenuChanged)
		{
			_nextHiddenTaskbarMaintenanceAt = nowSeconds + HiddenTaskbarMaintenanceSeconds;
			_hiddenTaskbarForegroundWindow = foregroundWindow;
			_hiddenTaskbarForegroundBounds = foregroundBounds;
			_hiddenTaskbarStartMenuOpen = startMenuOpen;
			SyncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			ReconcileExpectedWindows(nowSeconds);
			TrackStartLaunch(nowSeconds);

			var flyout = _taskbarFlyoutPoint = GetTaskbarFlyoutAnchor(foregroundWindow);
			UpdateTaskbarFlyoutExclusion(nowSeconds, flyout);
			bool menuOrFlyoutOpen = _taskbarMenuOpen || HasOpenIconFlyout() || startMenuOpen;
			bool previewOpen = _taskbarPreviewController?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && RectContainsPoint(bar.MonitorBounds, point);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, false, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				RelayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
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
			if (bar.IsFullscreen() || !_settings.TaskbarAutoHide || !_loopCursorValid)
				continue;
			bar.UpdatePointerInteraction(nowSeconds, false, _loopCursorValid, _loopCursor, GetLoopForeignForegroundWindow(), foregroundWindow);
			if (bar.IsVisibleOrRevealing() || bar.HasPointerInteraction())
				visible = true;
		}
		return visible;
	}

	private void TickTaskbarFrame(double nowSeconds, float frameDeltaSeconds, bool refreshLayout, bool hasVisibleIslandContent, ref bool anyWindowDirty, LoopDiagnosticsTracker diagnostics)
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

			SyncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			ReconcileExpectedWindows(nowSeconds);
			TrackStartLaunch(nowSeconds);

			nint foregroundWindow = _loopForegroundWindow;
			nint foreignForegroundWindow = GetLoopForeignForegroundWindow();
			var flyout = _taskbarFlyoutPoint = GetTaskbarFlyoutAnchor(foregroundWindow);
			UpdateTaskbarFlyoutExclusion(nowSeconds, flyout);
			bool startMenuOpen = WindowServices.StartMenu.IsOpen;
			bool menuOrFlyoutOpen = _taskbarMenuOpen || HasOpenIconFlyout() || startMenuOpen;
			bool previewOpen = _taskbarPreviewController?.IsOpenOrOnScreen() == true;
			bool ownOverlayForeground = HasOwnOverlayForeground();
			bool captureGlass = ShouldCaptureTaskbarGlass();
			double captureInterval = _performance.GetMotionFrameStepIntervalSeconds();
			bool onBattery = IsOnBatteryPower();
			diagnostics.WorkPhase(6);
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && RectContainsPoint(bar.MonitorBounds, point);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
				anyWindowDirty |= bar.UpdatePointerInteraction(nowSeconds, refreshLayout, _loopCursorValid, _loopCursor, foreignForegroundWindow, foregroundWindow);
				bool keepBarForOverlay = startMenuOpen || (ownOverlayForeground && (menuOrFlyoutOpen || previewOpen || bar.HasPointerInteraction()));
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, hasVisibleIslandContent, foregroundWindow) && !flyoutOnMonitor && !keepBarForOverlay);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				if (bar.IsVisibleOrRevealing())
					bar.UpdateBackdropCapture(captureGlass, captureInterval, _settings.Motion, onBattery);
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
				RelayTrayHover(bar, menuOrFlyoutOpen || flyoutOnMonitor);
			}
			diagnostics.WorkPhase(7);

			bool sceneChanged = false;
			BarInputs? inputs = null;
			if (HasVisibleTaskbarOverlay() || menuOrFlyoutOpen ||
				_taskbarPreviewController?.IsOpenOrOnScreen() == true || IsTaskbarPreviewAnimating())
			{
				inputs = UpdateBarInputs(nowSeconds, out sceneChanged);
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
					bar.AdvanceAnimations(frameDeltaSeconds * animationSpeed, _loopCursorValid, _loopCursor);
			}
			if (sceneChanged || nowSeconds >= _nextBarPlacementUpdateAt)
				ApplyBarPlacements(nowSeconds);
			TickTaskbarPreview(nowSeconds, frameDeltaSeconds, flyout.HasValue, ref anyWindowDirty);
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
		if (_taskbarNeedsRebuild || ShouldUseCustomTaskbar() != (_primaryTaskbarOverlay != null))
			return true;
		return _primaryTaskbarOverlay != null &&
			(_taskbarAllMonitorsEnabled != _settings.TaskbarEveryScreen || _taskbarTopmost != UsesIslandTaskbarStyle() ||
			 _taskbarSide != IslandSide || (_taskbarSide != IslandSide.Bottom && _taskbarPosition != _settings.Position));
	}

	private void RefreshTaskbarPinsAndScreenMode(double nowSeconds)
	{
		if (nowSeconds >= _nextTaskbarPinCheckAt)
		{
			_nextTaskbarPinCheckAt = nowSeconds + 5;
			if (TaskbarPinStore.HasPinsChanged())
				_taskbarPinsDirty = true;
		}
		if (_taskbarPinsDirty)
			ReconcileTaskbarPins();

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
		bool reuseApps = CanReuseTaskbarApps(_barInputs, inputs);
		TaskbarScene nextScene = BuildTaskbarScene(inputs);
		bool reuseLayout = CanReuseTaskbarLayout(_taskbarScene, nextScene);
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
				: BuildAppsForMonitor(inputs, bar);
			var scene = _taskbarScene with { Apps = apps, Tray = Array.Empty<TrayIconState>() };
			bool reuseBarLayout = _taskbarScenesByOverlay.TryGetValue(bar, out var oldScene) && CanReuseTaskbarLayout(oldScene, scene);
			_taskbarScenesByOverlay[bar] = scene;
			if (reuseBarLayout)
				bar.NeedsRedraw = true;
			else
				bar.ApplyArrangement(bar.TaskbarRenderer.BuildArrangement(scene));
		}
		RefreshOpenIconFlyout();
		// A failed layout should be retried with the same inputs on the next frame.
		_barInputs = inputs;
	}

	private BarPlacementCalculator.SnapshotBuilder? _barPlacements;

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

	private bool UpdateTaskbarBars()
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
			rendered |= TickTaskbarPreviewController();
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
		else if (bar.GetTooltipSlot() is { } slot && !_taskbarMenuOpen && !HasOpenIconFlyout())
		{
			if (slot.Kind != TaskbarSlotKind.Tray || !IsTrayPopupShown(bar))
			{
				label = GetTaskbarSlotTooltip(bar, slot, scene);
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

	private bool NeedsTaskbarAnimationFrame()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.NeedsAnimationFrame()) return true;
		return IsTaskbarPreviewAnimating();
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows.Count > 0 && IslandWindow.PanelController.ReduceMotion;

	private void ResetTaskbarOverlays()
	{
		foreach (var bar in GetTaskbarOverlays())
		{
			bar.RefreshCaptureExclusion();
		}
		_taskbarPreviewController?.ReapplyCaptureExclusion();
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

		var (inFront, kept) = CheckTaskbarBarForeground(bar, foregroundWindow);
		return kept || (inFront && (bar != _primaryTaskbarOverlay || hasVisibleIslandContent));
	}

	private static bool IsWindowObscuringTaskbarBar(TaskbarOverlayController bar, NativeRect windowRect)
	{
		return global::Glimbar.Core.Common.WindowStatePredicate.IsDockedToEdge(bar.Edge, (Left: windowRect.Left, Top: windowRect.Top, Right: windowRect.Right, Bottom: windowRect.Bottom), (Left: bar.MonitorBounds.Left, Top: bar.MonitorBounds.Top, Right: bar.MonitorBounds.Right, Bottom: bar.MonitorBounds.Bottom), bar.GetExpandedThicknessPixels());
	}
}
