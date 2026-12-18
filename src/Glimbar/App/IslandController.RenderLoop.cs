using System;
using System.Diagnostics;
using System.Linq;
using Glimbar.Core.Activities;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Demo;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const double DormantMaintenanceSeconds = 1.0;
	private const uint DormantTaskbarPollDelayMs = 100u;
	private const uint DormantFocusTimerDelayMs = 250u;
	private const uint DormantIdleDelayMs = 1000u;
	private double _nextDormantMaintenanceAt;
	private double _nextVisibleMaintenanceAt;

	private void RunRenderLoop()
	{
		_graphicsRecovery.HookGraphicsDeviceStall();
		_memory.HookRendererMemoryDump();

		long previousFrame = Stopwatch.GetTimestamp();
		LoopDiagnosticsTracker diagnostics = _performance.StartLoopDiagnostics(_uptimeStopwatch.Elapsed.TotalSeconds);
		var panelFrame = new PanelFrame(BuildPanelContent);
		int failures = 0;
		while (_renderLoopRunning)
		{
			try
			{
				diagnostics.BeginPass();
				_memory.LogMemoryGrowth("the wait");
				if (!IslandWindow.Overlay.ProcessPendingMessages())
				{
					RequestShutdown("Windows' quit message reached the loop");
					break;
				}
				_memory.LogMemoryGrowth("the messages");
				diagnostics.AfterMessages();
				diagnostics.ApplyTestScenarios();
				ProcessPendingWork();
				diagnostics.WorkPhase(0);

				double now = _uptimeStopwatch.Elapsed.TotalSeconds;
				UpdateFrameServices(now, diagnostics);
				diagnostics.WorkPhase(1);
				var (nearby, open, refreshLayout) = UpdateWindowInteraction(now, diagnostics);
				RefreshDesktopWidgetVisibility(now);
				double hudRemaining = UpdateHudVisibility(now, open);
				TickAnimationClock(now);

				bool redrawAll = _redraw.Consume();
				bool visibleIsland = HasVisibleIslandWindow();
				bool activeTaskbar = NeedsTaskbarOverlayFrame(now);
				bool activeRing = _altTabRing.IsVisible || _altTabRing.NeedsAnimationFrame || _altTabRing.HasPendingKeys;
				bool activeSnow = _snowSimulation.IsAnimating ||
					(ShouldRunDesktopSnow() && !IslandWindow.PanelController.ReduceMotion);
				bool active = redrawAll || visibleIsland || activeTaskbar || activeRing || activeSnow || _chromaActive;
				bool desktopWidgetsConfigured = _desktopLayout.Visible != WidgetTiles.None ||
					!_desktopLayout.Items.IsEmpty || _requestedWidgetWallpaper;
				bool statsVisibleNow = _systemStats.IsStatsStripVisible();
				bool periodicUpdate = NeedsPeriodicUpdate(statsVisibleNow);
				double periodicRemaining = periodicUpdate ? Math.Max(0.0, _nextPeriodicFrameAt - now) : double.MaxValue;
				bool periodicDue = periodicUpdate && periodicRemaining <= 0.0;
				bool dormantDue = now >= _nextDormantMaintenanceAt;
				bool refreshIsland = visibleIsland
					? redrawAll || activeRing || _chromaActive || hudRemaining > 0 ||
						HasImmediateIslandWork() || now >= _nextVisibleMaintenanceAt || periodicDue || IsIdleFaceTextDue(now)
					: redrawAll || dormantDue || activeRing || _chromaActive;

				if (!active)
				{
					if (now >= _nextDormantMaintenanceAt)
					{
						_nextDormantMaintenanceAt = now + DormantMaintenanceSeconds;
						RefreshWidgetPanel();
						SynchronizeFrameContent(now, diagnostics);
						TickSnow(now);
						_memory.TickMemoryMaintenance(false);
						_graphicsRecovery.TickGraphicsAdapterWatcher(now);
						_graphicsRecovery.CheckStallAndMemory(now);
						if (_redraw.Consume())
						{
							redrawAll = true;
							active = true;
						}
					}
					if (!active && HasTaskbarOverlayWork(now) && TickHiddenTaskbarFrame(now, refreshLayout))
						active = true;
					if (!active && desktopWidgetsConfigured)
					{
						panelFrame.Begin(now);
						RenderDesktopWidgets(now, panelFrame);
					}
					diagnostics.WorkPhase(17);
					if (!active)
					{
						OverlayWindow.WaitForMessages([], GetDormantWaitDelay(now));
						previousFrame = Stopwatch.GetTimestamp();
						failures = 0;
						continue;
					}
				}
				else if (visibleIsland && !refreshIsland && !activeTaskbar &&
					!(HasTaskbarOverlayWork(now) && TickHiddenTaskbarFrame(now, refreshLayout)))
				{
					// Keep pointer polling responsive, but do not rebuild models and audio state
					// at pointer frequency while the visible island is completely still.
					if (desktopWidgetsConfigured)
					{
						panelFrame.Begin(now);
						RenderDesktopWidgets(now, panelFrame);
					}
					if (activeSnow)
						TickSnow(now);
					uint delay = FrameScheduling.IdleDelay(nearby, hudRemaining);
					if (periodicUpdate)
						delay = FrameScheduling.LimitDelay(delay, periodicRemaining);
					if (HasTaskbarOverlayWork(now) && NeedsHiddenTaskbarPointerPoll())
						delay = Math.Min(delay, DormantTaskbarPollDelayMs);
					delay = Math.Min(delay, GetIdleFrameDelayMs(now));
					delay = Math.Min(delay, GetIdleMediaDelayMs(now));
					delay = Math.Min(delay, GetSnowFrameDelayMs(now));
					if (IsFlyoutRegionAdjustmentActive())
						delay = Math.Min(delay, 30u);
					OverlayWindow.WaitForMessages([], delay);
					previousFrame = Stopwatch.GetTimestamp();
					failures = 0;
					continue;
				}
				if (visibleIsland && refreshIsland)
					_nextVisibleMaintenanceAt = now + DormantMaintenanceSeconds;
				if (!visibleIsland && dormantDue)
					_nextDormantMaintenanceAt = now + DormantMaintenanceSeconds;
				if (periodicDue)
					_nextPeriodicFrameAt = now + (statsVisibleNow ? 0.1 : 1.0);

				if (refreshIsland)
					RefreshWidgetPanel();
				long timestamp = Stopwatch.GetTimestamp();
				float elapsed = (float)Stopwatch.GetElapsedTime(previousFrame, timestamp).TotalSeconds;
				previousFrame = timestamp;
				bool battery = IsOnBatteryPower();
				bool islandAnimating = refreshIsland && visibleIsland && AdvanceIslandAnimations(elapsed, battery);
				diagnostics.WorkPhase(5);
				if (HasTaskbarOverlayWork(now))
					TickTaskbarFrame(now, elapsed, refreshLayout, HasForegroundFullscreenContent(), ref nearby, diagnostics);
				bool animating = islandAnimating | NeedsTaskbarAnimationFrame();
				_altTabRing.Tick(now, elapsed, _loopForegroundWindow);
				_graphicsRecovery.TickGraphicsAdapterWatcher(now);
				animating |= _altTabRing.NeedsAnimationFrame;
				if (!refreshIsland && visibleIsland && HasImmediateIslandWork())
					refreshIsland = true;
				diagnostics.WorkPhase(10);
				_memory.LogMemoryGrowth("the models, input and bar");
				bool statsVisible = refreshIsland && SynchronizeFrameContent(now, diagnostics);
				diagnostics.WorkPhase(11);
				if (refreshIsland)
					_wallpaper.LogStartupOnce(now);
				diagnostics.WorkPhase(12);

				if (refreshIsland || desktopWidgetsConfigured)
				{
					panelFrame.Begin(now);
					RenderDesktopWidgets(now, panelFrame);
				}
				diagnostics.WorkPhase(13);
				var (visible, drewIsland, skipped) = refreshIsland
					? RenderIslands(now, battery, diagnostics, panelFrame, redrawAll)
					: (visibleIsland, false, false);
				diagnostics.WorkPhase(14);
				_memory.LogMemoryGrowth("the island's pass");
				bool drewTaskbar = UpdateTaskbarBars();
				diagnostics.WorkPhase(15);
				_memory.LogMemoryGrowth("the bar's frame");
				bool drewRing = _altTabRing.TryRenderFrame();
				diagnostics.EndPass(drewIsland, drewTaskbar, drewRing);
				diagnostics.WorkPhase(16);
				_memory.LogMemoryGrowth("the ring's frame");
				if (refreshIsland || activeSnow)
					TickSnow(now);
				_memory.LogMemoryGrowth("the snow");
				_graphicsRecovery.CheckStallAndMemory(now);
				diagnostics.WorkPhase(17);

				if (PerformanceProfile.ShouldSkipFrame(visible || _chromaActive, animating))
				{
					_memory.TickMemoryMaintenance(false);
					OverlayWindow.WaitForMessages([], Math.Min(100u, GetSnowFrameDelayMs(now)));
					previousFrame = Stopwatch.GetTimestamp();
				}
				else
				{
					if (islandAnimating || open || HasTaskbarPointerInteraction())
						_memory.MarkInteraction(now);
					if (animating)
					{
						// Active animations include presentation time in the next frame delta.
						bool presented = drewIsland || drewTaskbar || drewRing;
						OverlayWindow.WaitForMessages([], FrameScheduling.AnimationDelay(presented, skipped));
					}
					else
					{
						WaitForNextUpdate(now, nearby, statsVisible, hudRemaining);
						previousFrame = Stopwatch.GetTimestamp();
					}
				}
				failures = 0;
			}
			catch (Exception error)
			{
				if (++failures >= 50)
					throw;
				if (failures == 1 || failures % 10 == 0)
					AppLogger.Log($"Loop pass failed ({failures} in a row): {error}");
				_redraw.Request();
				OverlayWindow.WaitForMessages([], 100);
				previousFrame = Stopwatch.GetTimestamp();
			}
		}
	}

	private void ProcessPendingWork()
	{
		StartupProfiler.RecordMilestoneOnce("the loop's first pass begins");
		ApplyPendingSettings();
		CommitHudRequest();
		_noticeQueue.DisposeRetiredIcons(_isHudNoticeImage ??= IsHudNoticeImage);
		_captureLibraryWatcher.ReleaseUnusedThumbnails();
		_shelfThumbnailCache.DisposeRetiredImages();
		OpenPendingCardPanel();
		while (_pendingUiActions.TryDequeue(out var action))
		{
			try { action(); }
			catch (Exception error) { AppLogger.Log("Loop work: " + error); }
		}

		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (_displayRebuildPending && now >= _displayRebuildAt)
		{
			_displayRebuildPending = false;
			RebuildIslandLayout(true);
			_monitorRecheckAt = _uptimeStopwatch.Elapsed.TotalSeconds + 1.5;
		}
		else if (_monitorRecheckAt >= 0 && now >= _monitorRecheckAt)
		{
			_monitorRecheckAt = -1;
			CheckPrimaryMonitorBounds();
		}
		if (_defaultAudioDeviceChanged)
		{
			_defaultAudioDeviceChanged = false;
			_audioOutputService.QueueDefaultDeviceRefresh();
		}
		if (_audioDevicesChanged)
		{
			_audioDevicesChanged = false;
			_audioSessionMonitor.RequestDeviceRebind();
		}
		if (_audioRefreshRequested)
		{
			_audioRefreshRequested = false;
			_audioSessionMonitor.DispatchPendingRefresh();
		}
		TickMediaSession();
	}

	private void UpdateFrameServices(double now, LoopDiagnosticsTracker diagnostics)
	{
		_graphicsRecovery.TickStallRescue(now);
		diagnostics.WorkPhase(18);
		TickFocusTimer(now);
		diagnostics.WorkPhase(19);
		TickLockKeyState(now);
		diagnostics.WorkPhase(20);
		_reminders.Tick(now);
		diagnostics.WorkPhase(21);
		if (_copiedClipboardText != null)
		{
			if (now < _clipboardFeedbackUntil + 0.05)
				_redraw.Request();
			else
				_copiedClipboardText = null;
		}
	}

	private (bool Nearby, bool Open, bool RefreshLayout) UpdateWindowInteraction(double now, LoopDiagnosticsTracker diagnostics)
	{
		SampleLoopInput();
		RefreshScreenshotSession();
		int shelfRows = (_shelfService.Items.Count + 3) / 4;
		bool nearby = false, open = false;
		IslandWindow? warmUpTarget = null;
		bool refreshLayout = now >= _nextLayoutRefreshAt;
		if (refreshLayout)
		{
			_nextLayoutRefreshAt = now + 0.5;
			ApplyTaskbarAutoHide();
		}
		bool windowDragged = _islandWindows.Count > 0 &&
			WindowServices.DragWatch.IsWindowBeingDragged(_loopLeftDown, Environment.TickCount64);
		foreach (var window in _islandWindows)
		{
			window.ForegroundWatcher.PollForOcclusionChanges();
			diagnostics.WorkPhase(2);
			window.PanelController.SetShelfRowCount(shelfRows);
			UpdateIslandPlacement(window, windowDragged);
			window.SettlePresentation();
			if (_onboarding.TourActive)
			{
				window.SetHidden(true);
			}
			if (!window.IsHidden && !window.IsSnapSuppressed)
			{
				if (refreshLayout)
					EnsureIslandOnTop(window);
				window.UpdatePointer(now, out bool pointerNearby, _loopCursorValid, _loopCursor, _loopLeftDown, _loopCursorVisible, windowDragged);
				nearby |= pointerNearby;
				if (pointerNearby || window.IsOpen)
					warmUpTarget ??= window;
				open |= window.IsOpen;
				if (window.IsOpen)
					_onboarding.MarkCardOpenedDuringOnboarding();
			}
			diagnostics.WorkPhase(3);
		}
		WarmUpCardPanels(now, nearby, open);
		WarmUpSingleCardPanel(now, warmUpTarget);
		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.CurrentOcclusion == Occlusion.Fullscreen)
			{
				fullscreen = true;
				break;
			}
		}
		bool suppressDrawers = fullscreen && !_loopCursorVisible;
		LiquidMorphController.SuppressedByFullscreen = fullscreen;
		_phoneShare.SetSuspended(suppressDrawers);
		_lyricsDrawer?.SetSuspended(suppressDrawers);
		diagnostics.WorkPhase(4);
		return (nearby, open, refreshLayout);
	}

	private void SampleLoopInput()
	{
		_loopCursorValid = Win32NativeApi.TryGetCursor(out _loopCursor, out _loopCursorVisible);
		_loopLeftDown = (Win32NativeApi.GetAsyncKeyState(1) & 0x8000) != 0;
		_loopForegroundWindow = Win32NativeApi.GetForegroundWindow();
		_loopForeignForegroundResolved = false;
	}

	private nint GetLoopForeignForegroundWindow()
	{
		if (!_loopForeignForegroundResolved)
		{
			_loopForeignForegroundWindow = TaskbarActivator.IsForeignProcessWindow(_loopForegroundWindow) ? _loopForegroundWindow : 0;
			_loopForeignForegroundResolved = true;
		}
		return _loopForeignForegroundWindow;
	}

	private double UpdateHudVisibility(double now, bool open)
	{
		if (open && _hudKind == HudKind.Notification && _hudVisibleUntil > now)
		{
			if (_noticeHoverStartedAt < 0)
				_noticeHoverStartedAt = now;
			if (now - Math.Max(_noticeHoverStartedAt, _lastHudNoticeSelectionAt) >= 0.5)
				DismissNotifications();
			else
				_hudVisibleUntil = Math.Max(_hudVisibleUntil, now + 1);
		}
		else
		{
			_noticeHoverStartedAt = -1;
		}
		double remaining = _hudVisibleUntil - now;
		bool notificationVisible = remaining > 0 && _hudKind == HudKind.Notification;
		foreach (var window in _islandWindows)
		{
			window.PanelController.UpdateHud(remaining > 0, _hudKind);
			if (_notificationHudWasVisible && !notificationVisible && IdleFaceKind == IdleFaceKind.Pet && window.PetSession is not null)
				window.NotifyPet(now);
		}
		_notificationHudWasVisible = notificationVisible;
		return remaining;
	}

	private bool AdvanceIslandAnimations(float elapsed, bool battery)
	{
		bool animating = false;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden)
				continue;
			int steps = PerformanceProfile.GetFrameStepCount(_settings.Motion, window.RefreshRate, battery, window.IsFullscreenOrGame);
			window.CompositionRenderer.SyncInterval = window.ScrollPhysics.GetSubsteps(steps);
			window.AdvanceAnimations(elapsed);
			if (window.IsHidden)
				continue;
			animating |= window.PanelController.IsAnimating || window.Renderer.NeedsRedraw;
		}
		return animating;
	}

	private bool SynchronizeFrameContent(double now, LoopDiagnosticsTracker diagnostics)
	{
		diagnostics.BeginSync();
		TickMediaAudio(now);
		diagnostics.Mark("music");
		bool readStats = _systemStats.NeedsSystemStats();
		bool statsVisible = _systemStats.IsStatsStripVisible();
		if (readStats)
		{
			_systemStats.RequestSample(statsVisible);
			foreach (var window in _islandWindows)
			{
				float width = window.Renderer.OverlayWidth;
				if (width > 0)
					window.PanelController.SetOverlayWidth(Math.Clamp(width, 76f, window.AvailableStageWidth));
			}
		}
		diagnostics.Mark("stats");
		_systemStats.UpdateSystemStats();
		diagnostics.Mark("fps");
		TickLiveActivity(now);
		diagnostics.Mark("activities");
		UpdateIdleFaceText(now);
		diagnostics.Mark("idle face");
		PersistActiveCardPanel();
		SurfaceSafetyGuard.UpdateHeartbeat();
		WallpaperSafetyGuard.ExpireStalePlaybackStart();
		_performance.LogPerformanceDiagnostics(now);
		diagnostics.Mark("the rest");
		diagnostics.EndSync();
		return statsVisible;
	}

	private (bool Visible, bool Drew, bool Skipped) RenderIslands(double now, bool battery, LoopDiagnosticsTracker diagnostics, PanelFrame panelFrame, bool redrawAll)
	{
		bool visible = false, drew = false, skipped = false;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden)
			{
				window.NeedsRedraw = true;
				continue;
			}
			visible = true;
			if (!window.PanelController.IsAnimating && !window.Renderer.NeedsRedraw && !redrawAll && !window.NeedsRedraw)
				continue;

			var media = _mediaSession.Snapshot;
			var clock = DateTimeOffset.Now;
			string message = _hudKind is HudKind.Charging or HudKind.Unplugged or HudKind.LowBattery
				? GetBatteryTimeText() : _hudMessage;
			var notices = _visibleHudNotices;
			var hud = new HudContent(_hudKind, _audioOutputService.VolumeSnapshot, _powerStatusMonitor.Snapshot,
				_displayBrightnessController.Snapshot, _connectedBluetoothDevice, notices.Current?.Item, message,
				_screenColour, _lastLockChange, notices.Index, notices.Count);
			panelFrame.EnsureContent();
			long start = Stopwatch.GetTimestamp();
			bool animating = window.PanelController.IsAnimating || window.Renderer.NeedsRedraw;
			_memory.LogMemoryGrowth("before the island's frame");
			panelFrame.Present(window, media, _mediaArtwork, hud, clock);
			_memory.LogMemoryGrowth("the island's frame");
			if (window.CompositionRenderer.LastFrameSkipped)
			{
				skipped = true;
				window.NeedsRedraw = true;
				diagnostics.RecordSkippedFrame();
				continue;
			}
			double frameMs = window.CompositionRenderer.GetTotalRenderMilliseconds();
			diagnostics.RecordDrawTime(start);
			if ((animating || window.Renderer.NeedsAnimationFrame) && now > 10 && !_altTabRing.IsVisible)
				ObserveFrameRate(window, frameMs, battery);
			_hasRenderedIsland = true;
			StartupProfiler.RecordMilestoneOnce("the island's first frame");
			if (window == IslandWindow)
			{
				LiquidMorphController.SetIslandBounds(window.GetIslandScreenBounds());
				LiquidMorphController.SetIslandWindowHandle(window.Overlay.Handle);
			}
			drew = true;
			diagnostics.RecordPresentation(_uptimeStopwatch.Elapsed.TotalMilliseconds);
		}
		return (visible, drew, skipped);
	}

	private void ObserveFrameRate(IslandWindow window, double frameMs, bool battery)
	{
		var physics = window.ScrollPhysics;
		bool wasSlow = physics.IsThrottled();
		int steps = PerformanceProfile.GetFrameStepCount(_settings.Motion, window.RefreshRate, battery, window.IsFullscreenOrGame);
		physics.ObserveFrame(frameMs, window.RefreshRate, steps);
		if (physics.IsThrottled() == wasSlow)
			return;
		AppLogger.Log(physics.IsThrottled()
			? $"Frames run slow ({frameMs:0.0} ms): drawing at half rate to stay even"
			: physics.IsFullRateTrialActive() ? "Frames: trying full rate again" : "Frames are quick again: full rate");
	}

	private void WaitForNextUpdate(double now, bool nearby, bool statsVisible, double hudRemaining)
	{
		if (_chromaActive || IsMediaVisibleOnVisibleWindow(false) || HasAnimatingVisibleWindow())
		{
			double start = _uptimeStopwatch.Elapsed.TotalSeconds;
			if (HasExpandedWindow())
				_memory.MarkInteraction(start);
			_memory.TickMemoryMaintenance(nearby);
			double interval = GetRenderLoopAnimationIntervalSeconds();
			if (_nextAnimatedFrameAt < start - interval)
				_nextAnimatedFrameAt = start;
			OverlayWindow.WaitForAnimation(Math.Min((_nextAnimatedFrameAt - start) * 1000, GetSnowFrameDelayMs(start)));
			double wake = _uptimeStopwatch.Elapsed.TotalSeconds;
			if (wake >= _nextAnimatedFrameAt - 0.001)
			{
				_redraw.Request();
				_nextAnimatedFrameAt = Math.Max(_nextAnimatedFrameAt + interval, wake);
			}
			return;
		}

		_memory.TickMemoryMaintenance(nearby);
		uint delay = FrameScheduling.IdleDelay(nearby, hudRemaining);
		if (NeedsPeriodicUpdate(statsVisible))
		{
			double interval = statsVisible ? 0.1 : 1;
			double remaining = Math.Min(_nextPeriodicFrameAt - now, interval);
			if (remaining <= 0)
			{
				_redraw.Request();
				_nextPeriodicFrameAt = now + interval;
				remaining = interval;
			}
			delay = FrameScheduling.LimitDelay(delay, remaining);
		}
		delay = Math.Min(delay, GetIdleFrameDelayMs(now));
		delay = Math.Min(delay, GetIdleMediaDelayMs(now));
		delay = Math.Min(delay, GetSnowFrameDelayMs(now));
		if (IsFlyoutRegionAdjustmentActive())
			delay = Math.Min(delay, 30u);
		OverlayWindow.WaitForMessages([], delay);
	}

	private bool NeedsPeriodicUpdate(bool statsVisible)
	{
		return statsVisible || _focusTimer.IsRunning() || _systemStats.IsIdleOrStatsVisible() || HasLiveWidgetPanel() ||
			_agents.HasNonIdleAgentSession() || _activeDurationTracker.IsSessionActive || _downloadFolderWatcher.NeedsPolling() ||
			_exportFolderWatcher.NeedsPolling() || _screenRecorder.IsRecording() ||
			DemoEnvironment.Recording || IsMediaVisibleOnVisibleWindow(true);
	}

	private bool HasVisibleIslandWindow()
	{
		foreach (var window in _islandWindows)
			if (!window.IsHidden)
				return true;
		return false;
	}

	private bool HasImmediateIslandWork()
	{
		if (_focusTimer.IsRunning() || _activeDurationTracker.IsSessionActive || IdleFaceKind == IdleFaceKind.Pet)
			return true;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden)
				continue;
			if (window.NeedsRedraw || window.PanelController.IsAnimating || window.Renderer.NeedsRedraw || window.Renderer.NeedsAnimationFrame)
				return true;
		}
		return false;
	}

	private bool IsMediaVisibleOnVisibleWindow(bool side)
	{
		if (!_mediaSession.Snapshot.IsPlaying)
			return false;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden || window.PanelController.ReduceMotion != side)
				continue;
			var controller = window.PanelController;
			if ((controller.Mode == IslandMode.Compact && controller.PrimaryActivity == IslandActivity.Media) ||
				(controller.Mode == IslandMode.Expanded && controller.CurrentPanel == CardPanel.Media))
				return true;
		}
		return false;
	}

	private double GetRenderLoopAnimationIntervalSeconds()
	{
		if (!IsMediaVisibleOnVisibleWindow(false) && !HasAnimatingVisibleWindow())
		{
			if (!_chromaActive || _chromaOnIslandOrBar)
				return GetAnimationClockFrameIntervalSeconds();
			return 1.0 / 12.0;
		}
		return GetScrollAwareFrameIntervalSeconds();
	}

	private bool HasAnimatingVisibleWindow()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (!window.IsHidden && window.Renderer.NeedsAnimationFrame)
				return true;
		}
		return false;
	}

	private bool HasExpandedWindow()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.PanelController.Mode == IslandMode.Expanded)
				return true;
		}
		return false;
	}

	private uint GetDormantWaitDelay(double now)
	{
		if (NeedsHiddenTaskbarPointerPoll())
			return DormantTaskbarPollDelayMs;
		if (_focusTimer.IsRunning())
			return DormantFocusTimerDelayMs;
		double hudRemaining = _hudVisibleUntil - now;
		if (hudRemaining > 0)
			return FrameScheduling.LimitDelay(DormantIdleDelayMs, hudRemaining);
		return DormantIdleDelayMs;
	}
}
