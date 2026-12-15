using System;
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
	private void TickTaskbarFrame(double nowSeconds, float frameDeltaSeconds, bool refreshLayout, bool hasVisibleIslandContent, ref bool anyWindowDirty)
	{
		try
		{
			if (nowSeconds >= _nextTaskbarRebuildAt && NeedsTaskbarRebuild())
				RebuildTaskbarOverlays(nowSeconds);
			if (_primaryTaskbarOverlay is not { } primary)
				return;

			SyncTaskbarNumberKeys();
			RefreshTaskbarPinsAndScreenMode(nowSeconds);
			if (refreshLayout)
				RecoverTaskbarDevices();
			ReconcileExpectedWindows(nowSeconds);
			TrackStartLaunch(nowSeconds);

			var flyout = _taskbarFlyoutPoint = GetTaskbarFlyoutAnchor();
			UpdateTaskbarFlyoutExclusion(flyout);
			bool menuOrFlyoutOpen = _taskbarMenuOpen || HasOpenIconFlyout();
			bool captureGlass = ShouldCaptureTaskbarGlass();
			double captureInterval = GetMotionFrameStepIntervalSeconds();
			bool onBattery = IsOnBatteryPower();
			foreach (var bar in GetTaskbarOverlays())
			{
				bool flyoutOnMonitor = flyout is { } point && RectContainsPoint(bar.MonitorBounds, point);
				bar.IsMenuOrFlyoutOpen = menuOrFlyoutOpen;
				anyWindowDirty |= bar.UpdatePointerInteraction(nowSeconds, refreshLayout);
				bar.SetFullscreen(IsTaskbarOverlayVisible(bar, hasVisibleIslandContent) && !flyoutOnMonitor);
				bar.SetAutoHide(_settings.TaskbarAutoHide);
				bar.RefreshAppBarBounds();
				bar.UpdateBackdropCapture(captureGlass, captureInterval, _settings.Motion, onBattery);
				bar.SetBackdropFrozen(flyoutOnMonitor);
				bar.ConfigureDockSwell(_settings.TaskbarDock, _settings.TaskbarDockSize);
			}

			var inputs = UpdateBarInputs(nowSeconds, out bool sceneChanged);
			if (sceneChanged)
				RefreshTaskbarScenes(primary, inputs);

			bool reduceMotion = ShouldReduceTaskbarMotion();
			float animationSpeed = global::Glimbar.Core.Media.Lyrics.AnimationSpeed.GetMultiplier(_settings.AnimationSpeed);
			foreach (var bar in GetTaskbarOverlays())
			{
				bar.ReduceMotion = reduceMotion;
				bar.AdvanceAnimations(frameDeltaSeconds * animationSpeed);
			}
			if (sceneChanged || nowSeconds >= _nextBarPlacementUpdateAt)
				ApplyBarPlacements(nowSeconds);
			TickTaskbarPreview(nowSeconds, frameDeltaSeconds, flyout.HasValue, ref anyWindowDirty);
			_taskbarFrameErrorCount = 0;
		}
		catch (Exception exception)
		{
			// An interrupted multi-monitor layout may have published only some of the scenes.
			_barInputs = null;
			HandleTaskbarTickError("pass", exception, nowSeconds, ref _taskbarFrameErrorCount);
		}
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
		_taskbarScene = BuildTaskbarScene(inputs);
		primary.ApplyArrangement(primary.TaskbarRenderer.BuildArrangement(_taskbarScene));
		// A rebuild clears the secondary scenes during teardown. All live bars share
		// the primary status and artwork. Only the app list can vary by monitor.
		foreach (var bar in _secondaryTaskbarOverlays)
		{
			var apps = _taskbarProgressMode == TaskProgressVisibility.AllScreens ? _taskbarScene.Apps
				: reuseApps && _taskbarScenesByOverlay.TryGetValue(bar, out var previous) ? previous.Apps
				: BuildAppsForMonitor(inputs, bar);
			var scene = _taskbarScene with { Apps = apps, Tray = Array.Empty<TrayIconState>() };
			_taskbarScenesByOverlay[bar] = scene;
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
		SKImage? labelIcon = null;
		if (bar.IsPullingPinOffBar()) label = GlimbarLocalization.Translate("Unpin from taskbar");
		else if (bar.IsDraggingFiles()) label = GlimbarLocalization.Translate("Pin to taskbar");
		else if (bar.GetTooltipSlot() is { } slot && !_taskbarMenuOpen && !HasOpenIconFlyout())
		{
			label = GetTaskbarSlotTooltip(slot, scene);
			if (slot.Kind == TaskbarSlotKind.Tray && slot.Index < scene.Tray.Count)
				labelIcon = scene.Tray[slot.Index].Icon;
		}
		bar.RenderScene(scene, label, labelIcon);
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

	private bool IsTaskbarOverlayVisible(TaskbarOverlayController bar, bool hasVisibleIslandContent)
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

		var (inFront, kept) = CheckTaskbarBarForeground(bar);
		return kept || (inFront && (bar != _primaryTaskbarOverlay || hasVisibleIslandContent));
	}

	private static bool IsWindowObscuringTaskbarBar(TaskbarOverlayController bar, NativeRect windowRect)
	{
		return global::Glimbar.Core.Common.WindowStatePredicate.IsDockedToEdge(bar.Edge, (Left: windowRect.Left, Top: windowRect.Top, Right: windowRect.Right, Bottom: windowRect.Bottom), (Left: bar.MonitorBounds.Left, Top: bar.MonitorBounds.Top, Right: bar.MonitorBounds.Right, Bottom: bar.MonitorBounds.Bottom), bar.GetExpandedThicknessPixels());
	}
}
