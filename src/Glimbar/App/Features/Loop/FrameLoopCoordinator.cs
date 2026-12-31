using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.Core.Activities;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Tray;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Loop;

internal sealed class FrameLoopCoordinator
{
	private const double DormantMaintenanceSeconds = 1.0;

	internal static readonly bool TraceRenderLoop = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly List<IslandWindow> _islandWindows;
	private readonly LiquidMorphService _liquidMorph;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly WindowDragWatch _dragWatch;
	private readonly Action<string> _requestShutdown;
	private readonly PanelSnapshotCoordinator _panelSnapshot;
	private readonly SettingsPreferencesCoordinator _settingsPreferences;
	private readonly LiveActivityCoordinator _activity;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly AltTabRingCoordinator _altTabRing;
	private readonly AgentsCoordinator _agents;
	private readonly AudioCoordinator _audio;
	private readonly CardWarmUpCoordinator _cardWarmUp;
	private readonly CaptureCoordinator _capture;
	private readonly ClipboardCoordinator _clipboard;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly DesktopSnowCoordinator _desktopSnow;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly DisplayCoordinator _display;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly DownloadFolderWatcher _downloadFolderWatcher;
	private readonly ExportFolderWatcher _exportFolderWatcher;
	private readonly FocusTimerCoordinator _focus;
	private readonly GraphicsRecoveryCoordinator _graphicsRecovery;
	private readonly HudCoordinator _hud;
	private readonly IdleFaceCoordinator _idleFace;
	private readonly MediaCoordinator _media;
	private readonly MemoryCoordinator _memory;
	private readonly NotificationCoordinator _notifications;
	private readonly OnboardingCoordinator _onboarding;
	private readonly PanelCoordinator _panelCoordinator;
	private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly PowerCoordinator _power;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly RemindersCoordinator _reminders;
	private readonly ShelfCoordinator _shelf;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly TaskbarFlyoutCoordinator _taskbarFlyouts;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly TrayCoordinator _tray;
	private readonly WidgetCoordinator _widgets;

	private readonly ConcurrentQueue<Action> _pendingUiActions = new ConcurrentQueue<Action>();
	private readonly RedrawRequest _redraw = new();
	private volatile bool _renderLoopRunning = true;
	private double _nextAnimatedFrameAt = double.PositiveInfinity;
	private double _nextPeriodicFrameAt;
	private double _nextStatsFrameAt;
	private double _nextLayoutRefreshAt;
	private double _nextDormantMaintenanceAt;
	private double _nextVisibleMaintenanceAt;
	private PixelPoint _loopCursor;
	private bool _loopCursorValid;
	private bool _loopLeftDown;
	private bool _loopCursorVisible;
	private nint _loopForegroundWindow;
	private nint _loopForeignForegroundWindow;
	private bool _loopForeignForegroundResolved;
	private bool _hasRenderedIsland;
	private volatile bool _maintenanceDirty = true;
	private AppSettings? _lastMaintenanceSettings;
	private nint _lastMaintenanceForegroundWindow;
	private PowerSnapshot _lastMaintenancePower;
	private VolumeSnapshot _lastMaintenanceVolume;
	private MicSnapshot _lastMaintenanceMic;
	private BluetoothDeviceInfo _lastMaintenanceBluetooth;
	private string _lastOutputName = "";
	private string _lastInputName = "";
	private PixelRect[] _pointerWakeRegions = [];

	private AppSettings _settings => _settingsStore.Current;

	internal FrameLoopCoordinator(
		RuntimeSettingsStore settingsStore,
		List<IslandWindow> islandWindows,
		LiquidMorphService liquidMorph,
		Stopwatch uptimeStopwatch,
		WindowDragWatch dragWatch,
		Action<string> requestShutdown,
		PanelSnapshotCoordinator panelSnapshot,
		SettingsPreferencesCoordinator settingsPreferences,
		LiveActivityCoordinator activity,
		SettingsCoordinator settingsCoordinator,
		AltTabRingCoordinator altTabRing,
		AgentsCoordinator agents,
		AudioCoordinator audio,
		CardWarmUpCoordinator cardWarmUp,
		CaptureCoordinator capture,
		ClipboardCoordinator clipboard,
		DeviceConnectivityCoordinator connectivity,
		DesktopSnowCoordinator desktopSnow,
		DesktopWidgetCoordinator desktopWidgets,
		DisplayCoordinator display,
		DisplayBrightnessController displayBrightnessController,
		DownloadFolderWatcher downloadFolderWatcher,
		ExportFolderWatcher exportFolderWatcher,
		FocusTimerCoordinator focus,
		GraphicsRecoveryCoordinator graphicsRecovery,
		HudCoordinator hud,
		IdleFaceCoordinator idleFace,
		MediaCoordinator media,
		MemoryCoordinator memory,
		NotificationCoordinator notifications,
		OnboardingCoordinator onboarding,
		PanelCoordinator panelCoordinator,
		PerformanceDiagnosticsCoordinator performance,
		PhoneShareCoordinator phoneShare,
		PowerCoordinator power,
		QuickSettingsCoordinator quickSettings,
		RemindersCoordinator reminders,
		ShelfCoordinator shelf,
		SystemStatsCoordinator systemStats,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarOverlayCoordinator taskbarOverlays,
		TrayCoordinator tray,
		WidgetCoordinator widgets)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_liquidMorph = liquidMorph;
		_uptimeStopwatch = uptimeStopwatch;
		_dragWatch = dragWatch;
		_requestShutdown = requestShutdown;
		_panelSnapshot = panelSnapshot;
		_settingsPreferences = settingsPreferences;
		_activity = activity;
		_settingsCoordinator = settingsCoordinator;
		_altTabRing = altTabRing;
		_agents = agents;
		_audio = audio;
		_cardWarmUp = cardWarmUp;
		_capture = capture;
		_clipboard = clipboard;
		_connectivity = connectivity;
		_desktopSnow = desktopSnow;
		_desktopWidgets = desktopWidgets;
		_display = display;
		_displayBrightnessController = displayBrightnessController;
		_downloadFolderWatcher = downloadFolderWatcher;
		_exportFolderWatcher = exportFolderWatcher;
		_focus = focus;
		_graphicsRecovery = graphicsRecovery;
		_hud = hud;
		_idleFace = idleFace;
		_media = media;
		_memory = memory;
		_notifications = notifications;
		_onboarding = onboarding;
		_panelCoordinator = panelCoordinator;
		_performance = performance;
		_phoneShare = phoneShare;
		_power = power;
		_quickSettings = quickSettings;
		_reminders = reminders;
		_shelf = shelf;
		_systemStats = systemStats;
		_taskbarFlyouts = taskbarFlyouts;
		_taskbarLayout = taskbarLayout;
		_taskbarOverlays = taskbarOverlays;
		_tray = tray;
		_widgets = widgets;
	}

	internal RedrawRequest Redraw => _redraw;
	internal ConcurrentQueue<Action> PendingUiActions => _pendingUiActions;
	internal PixelPoint Cursor => _loopCursor;
	internal bool CursorValid => _loopCursorValid;
	internal nint ForegroundWindow => _loopForegroundWindow;
	internal bool HasRenderedIsland => _hasRenderedIsland;

	internal void Post(Action action)
	{
		_pendingUiActions.Enqueue(action);
		_display.InvalidateIsland();
	}

	internal void Stop() => _renderLoopRunning = false;

	internal void Run(Action? afterFirstPass = null)
	{
		_graphicsRecovery.HookGraphicsDeviceStall();
		_memory.HookRendererMemoryDump();
		// Every monitor receives the same foreground WinEvent. The primary HWND survives layout changes.
		_islandWindows[0].ForegroundWatcher.ForegroundChanged += InvalidateMaintenanceFromForeground;

		long previousFrame = Stopwatch.GetTimestamp();
		LoopDiagnosticsTracker diagnostics = _performance.StartLoopDiagnostics(_uptimeStopwatch.Elapsed.TotalSeconds);
		var panelFrame = new PanelFrame(_panelSnapshot.Build);
		int failures = 0;
		while (_renderLoopRunning)
		{
			try
			{
				diagnostics.BeginPass(_performance.FrameTimings);
				_memory.LogMemoryGrowth("the wait");
				if (!_islandWindows[0].Overlay.ProcessPendingMessages())
				{
					_requestShutdown("Windows' quit message reached the loop");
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
				var (nearby, open, refreshLayout, windowDragged) = UpdateWindowInteraction(now, diagnostics);
				if (afterFirstPass is null) _desktopWidgets.RefreshVisibility(now);
				double hudRemaining = UpdateHudVisibility(now, windowDragged);
				_idleFace.TickPets(now);
				_display.TickAnimationClock(now);
				TickAnimatedIslands(now);
				bool maintenanceInvalidated = ConsumeMaintenanceInvalidation();

				bool redrawAll = _redraw.Consume() || afterFirstPass != null;
				bool visibleIsland = HasVisibleIslandWindow();
				bool activeTaskbar = _taskbarOverlays.NeedsTaskbarOverlayFrame(now);
				bool hasTaskbar = activeTaskbar || _taskbarOverlays.PrimaryContext != null;
				bool activeRing = _altTabRing.HasWork;
				bool activeSnow = _desktopSnow.IsAnimating ||
					(_desktopSnow.ShouldRun() && !_islandWindows[0].PanelController.ReduceMotion);
				bool active = redrawAll || visibleIsland || activeTaskbar || activeRing || activeSnow || _display.ChromaActive;
				bool desktopWidgetsConfigured = _desktopWidgets.NeedsRender;
				bool statsVisibleNow = visibleIsland && _systemStats.IsStatsStripVisible();
				bool periodicUpdate = visibleIsland && NeedsPeriodicUpdate();
				bool periodicDue = periodicUpdate && now >= _nextPeriodicFrameAt;
				if (periodicDue)
				{
					_nextPeriodicFrameAt = now + 1;
					foreach (var window in _islandWindows)
						if (!window.IsHidden && NeedsClockRedraw(window.PanelController))
							window.NeedsRedraw = true;
				}
				if (statsVisibleNow && now >= _nextStatsFrameAt)
				{
					_nextStatsFrameAt = now + 0.1;
					foreach (var window in _islandWindows)
						if (!window.IsHidden && window.PanelController.OverlayActive) window.NeedsRedraw = true;
				}
				double periodicAt = Math.Min(periodicUpdate ? _nextPeriodicFrameAt : double.PositiveInfinity,
					statsVisibleNow ? _nextStatsFrameAt : double.PositiveInfinity);
				bool dormantDue = maintenanceInvalidated || now >= _nextDormantMaintenanceAt;
				bool refreshIsland = visibleIsland
					? redrawAll || (hudRemaining > 0 && _hud.Kind == HudKind.Volume) ||
						HasImmediateIslandWork() || maintenanceInvalidated || now >= _nextVisibleMaintenanceAt || periodicDue || _idleFace.IsTextDue(now)
					: redrawAll || dormantDue;

				if (!active)
				{
					if (dormantDue)
					{
						_nextDormantMaintenanceAt = now + DormantMaintenanceSeconds;
						_widgets.RefreshWidgetPanel(_desktopWidgets.ConfiguredTiles, _desktopWidgets.VisibleTiles);
						SynchronizeFrameContent(now, diagnostics, maintenanceInvalidated, statsVisibleNow);
						refreshIsland = false;
						_desktopSnow.Tick(now);
						_memory.TickMemoryMaintenance(false);
						_graphicsRecovery.TickGraphicsAdapterWatcher(now);
						_graphicsRecovery.CheckStallAndMemory(now);
						if (_redraw.Consume())
						{
							redrawAll = true;
							active = true;
						}
					}
					if (!active && hasTaskbar && _taskbarOverlays.TickHiddenTaskbarFrame(now, refreshLayout))
						active = true;
					if (!active && desktopWidgetsConfigured)
					{
						panelFrame.Begin(now);
						_desktopWidgets.Render(now, panelFrame);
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
				else if (visibleIsland && !refreshIsland && !activeTaskbar && !activeRing &&
					!(hasTaskbar && _taskbarOverlays.TickHiddenTaskbarFrame(now, refreshLayout)))
				{
					// Keep pointer polling responsive, but do not rebuild models and audio state
					// at pointer frequency while the visible island is completely still.
					if (desktopWidgetsConfigured)
					{
						panelFrame.Begin(now);
						_desktopWidgets.Render(now, panelFrame);
					}
					if (activeSnow)
						_desktopSnow.Tick(now);
					WaitForNextUpdate(now, nearby, periodicAt, hudRemaining, open, activeTaskbar);
					previousFrame = Stopwatch.GetTimestamp();
					failures = 0;
					continue;
				}
				if (visibleIsland && refreshIsland)
					_nextVisibleMaintenanceAt = now + DormantMaintenanceSeconds;
				if (!visibleIsland && dormantDue)
					_nextDormantMaintenanceAt = now + DormantMaintenanceSeconds;
				if (refreshIsland)
					_widgets.RefreshWidgetPanel(_desktopWidgets.ConfiguredTiles, _desktopWidgets.VisibleTiles);
				long timestamp = Stopwatch.GetTimestamp();
				float elapsed = (float)Stopwatch.GetElapsedTime(previousFrame, timestamp).TotalSeconds;
				previousFrame = timestamp;
				bool battery = _display.IsOnBatteryPower();
				if (refreshIsland && visibleIsland) AdvanceIslandAnimations(elapsed);
				diagnostics.WorkPhase(5);
				if (hasTaskbar)
					_taskbarOverlays.TickTaskbarFrame(now, elapsed, refreshLayout, _display.HasForegroundFullscreenContent(), ref nearby, diagnostics);
				bool animating = _taskbarOverlays.NeedsTaskbarAnimationFrame();
				_altTabRing.Tick(now, elapsed, _loopForegroundWindow);
				_graphicsRecovery.TickGraphicsAdapterWatcher(now);
				if (!refreshIsland && visibleIsland && HasImmediateIslandWork())
					refreshIsland = true;
				diagnostics.WorkPhase(10);
				_memory.LogMemoryGrowth("the models, input and bar");
				if (refreshIsland)
					SynchronizeFrameContent(now, diagnostics, maintenanceInvalidated, statsVisibleNow);
				diagnostics.WorkPhase(11);
				if (refreshIsland && !_hasRenderedIsland)
					StartupProfiler.RecordMilestoneOnce("the first frames are about to be drawn");
				diagnostics.WorkPhase(12);

				if (refreshIsland || desktopWidgetsConfigured)
				{
					panelFrame.Begin(now);
					if (afterFirstPass is null) _desktopWidgets.Render(now, panelFrame);
				}
				diagnostics.WorkPhase(13);
				var (visible, drewIsland, skipped, islandAnimating) = refreshIsland
					? RenderIslands(now, battery, diagnostics, panelFrame, redrawAll)
					: (visibleIsland, false, false, false);
				diagnostics.WorkPhase(14);
				_memory.LogMemoryGrowth("the island's pass");
				bool drewTaskbar = _taskbarOverlays.UpdateTaskbarBars();
				diagnostics.WorkPhase(15);
				_memory.LogMemoryGrowth("the bar's frame");
				bool drewRing = _altTabRing.TryRenderFrame();
				animating |= islandAnimating || _altTabRing.NeedsAnimationFrame;
				diagnostics.EndPass(drewIsland, drewTaskbar, drewRing);
				diagnostics.WorkPhase(16);
				_memory.LogMemoryGrowth("the ring's frame");
				if (refreshIsland || activeSnow)
					_desktopSnow.Tick(now);
				_memory.LogMemoryGrowth("the snow");
				_graphicsRecovery.CheckStallAndMemory(now);
				diagnostics.WorkPhase(17);

				// Hidden islands and auto-hidden bars may never present. Finish startup after their first pass.
				if (afterFirstPass is { } start && _renderLoopRunning)
				{
					afterFirstPass = null;
					start();
				}

				if (PerformanceProfile.ShouldSkipFrame(visible || _display.ChromaActive || _altTabRing.IsSelecting, animating))
				{
					_memory.TickMemoryMaintenance(false);
					OverlayWindow.WaitForMessages([], Math.Min(100u, _desktopSnow.GetFrameDelayMs(now)));
					previousFrame = Stopwatch.GetTimestamp();
				}
				else
				{
					if (islandAnimating || open || _taskbarLayout.HasTaskbarPointerInteraction())
						_memory.MarkInteraction(now);
					if (animating)
					{
						// Active animations include presentation time in the next frame delta.
						bool presented = drewIsland || drewTaskbar || drewRing;
						OverlayWindow.WaitForMessages([], FrameScheduling.AnimationDelay(presented, skipped));
					}
					else
					{
						_memory.TickMemoryMaintenance(nearby);
						WaitForNextUpdate(now, nearby, periodicAt, hudRemaining, open, activeTaskbar || activeRing);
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
		_settingsPreferences.ApplyPendingSettings();
		_capture.ReleaseUnusedThumbnails();
		_shelf.ReleaseRetiredImages();
		_panelCoordinator.OpenPendingCardPanel();
		while (_pendingUiActions.TryDequeue(out var action))
		{
			_maintenanceDirty = true;
			try { action(); }
			catch (Exception error) { AppLogger.Log("Loop work: " + error); }
		}

		_display.TickDisplayChanges(_uptimeStopwatch.Elapsed.TotalSeconds);
		_audio.ProcessPendingAudioChanges();
		_media.TickSession();
	}

	private void UpdateFrameServices(double now, LoopDiagnosticsTracker diagnostics)
	{
		_graphicsRecovery.TickStallRescue(now);
		diagnostics.WorkPhase(18);
		_focus.Tick(now);
		diagnostics.WorkPhase(19);
		_quickSettings.TickLockKeyState(now);
		diagnostics.WorkPhase(20);
		_reminders.Tick(now);
		diagnostics.WorkPhase(21);
		if (_clipboard.TickFeedback(now))
			_redraw.Request();
	}

	private (bool Nearby, bool Open, bool RefreshLayout, bool WindowDragged) UpdateWindowInteraction(double now, LoopDiagnosticsTracker diagnostics)
	{
		SampleLoopInput();
		_capture.RefreshScreenshotSession();
		int shelfRows = _shelf.RowCount;
		bool nearby = false, open = false;
		bool refreshLayout = now >= _nextLayoutRefreshAt;
		if (refreshLayout) _settingsPreferences.CheckAppearanceSchedule();
		foreach (var window in _islandWindows)
			window.ForegroundWatcher.PollForOcclusionChanges();
		// Resolve call privacy before routing this frame's notifications, even while the island is hidden.
		_maintenanceDirty |= _audio.ObserveCallActivity(_audio.MicSnapshot.ByApp, now);
		refreshLayout |= _settingsPreferences.UpdateScene();
		if (refreshLayout)
		{
			_nextLayoutRefreshAt = now + 0.5;
			_tray.ApplyTaskbarAutoHide();
		}
		bool windowDragged = _islandWindows.Count > 0 &&
			_dragWatch.IsWindowBeingDragged(_loopLeftDown, Environment.TickCount64);
		foreach (var window in _islandWindows)
		{
			diagnostics.WorkPhase(2);
			window.PanelController.SetShelfRowCount(shelfRows);
			_display.UpdateIslandPlacement(window, windowDragged, _onboarding.TourActive);
			window.SettlePresentation();
			bool topmostCheck = !window.IsHidden && window.ConsumeTopmostCheckRequest();
			if (!window.IsHidden && !window.IsSnapSuppressed)
			{
				if (refreshLayout || topmostCheck)
					PanelCoordinator.EnsureIslandOnTop(window);
				if (!window.IsFullscreenHudOnly || window.HudNotification != null)
				{
					window.UpdatePointer(now, out bool pointerNearby, _loopCursorValid, _loopCursor, _loopLeftDown, _loopCursorVisible, windowDragged);
					nearby |= pointerNearby;
					open |= window.IsOpen;
					if (window.IsOpen)
						_onboarding.MarkCardOpenedDuringOnboarding();
				}
			}
			window.RefreshGlassCaptureState();
			diagnostics.WorkPhase(3);
		}
		UpdatePointerWakeRegions();
		if (_hasRenderedIsland) _cardWarmUp.WarmUpCardPanels(now, nearby, open);
		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.CurrentOcclusion == Occlusion.Fullscreen)
			{
				fullscreen = true;
				break;
			}
		}
		bool presenting = _settings.ActiveScene == "presentation";
		bool suppressDrawers = presenting || (fullscreen && !_loopCursorVisible);
		_liquidMorph.SuppressedByFullscreen = presenting || fullscreen;
		_phoneShare.SetSuspended(suppressDrawers);
		_media.LyricsDrawer?.SetSuspended(suppressDrawers);
		diagnostics.WorkPhase(4);
		return (nearby, open, refreshLayout, windowDragged);
	}

	private void SampleLoopInput()
	{
		_loopCursorValid = Win32NativeApi.TryGetCursor(out _loopCursor, out _loopCursorVisible);
		_loopLeftDown = (Win32NativeApi.GetAsyncKeyState(1) & 0x8000) != 0;
		_loopForegroundWindow = Win32NativeApi.GetForegroundWindow();
		ScreenshotSessionDetector.ObserveForeground(_loopForegroundWindow);
		_loopForeignForegroundResolved = false;
	}

	private bool ConsumeMaintenanceInvalidation()
	{
		AppSettings settings = _settings;
		PowerSnapshot power = _power.Snapshot;
		VolumeSnapshot volume = _audio.VolumeSnapshot;
		MicSnapshot mic = _audio.MicSnapshot;
		BluetoothDeviceInfo bluetooth = _connectivity.ConnectedBluetoothDevice;
		string outputName = _audio.OutputName;
		string inputName = _audio.InputName;
		bool changed = _maintenanceDirty || _lastMaintenanceSettings is null
			|| !ReferenceEquals(_lastMaintenanceSettings, settings)
			|| _lastMaintenanceForegroundWindow != _loopForegroundWindow
			|| _lastMaintenancePower != power
			|| _lastMaintenanceVolume != volume
			|| _lastMaintenanceMic != mic
			|| _lastMaintenanceBluetooth != bluetooth
			|| _lastOutputName != outputName
			|| _lastInputName != inputName;
		if (!changed)
			return false;
		_lastMaintenanceSettings = settings;
		_lastMaintenanceForegroundWindow = _loopForegroundWindow;
		_lastMaintenancePower = power;
		_lastMaintenanceVolume = volume;
		_lastMaintenanceMic = mic;
		_lastMaintenanceBluetooth = bluetooth;
		_lastOutputName = outputName;
		_lastInputName = inputName;
		_maintenanceDirty = false;
		return true;
	}

	private void InvalidateMaintenanceFromForeground()
	{
		// Foreground changes also raise TopmostOrderChanged, which wakes the shared loop once.
		_maintenanceDirty = true;
	}

	internal nint GetLoopForeignForegroundWindow()
	{
		if (!_loopForeignForegroundResolved)
		{
			_loopForeignForegroundWindow = TaskbarActivator.IsForeignProcessWindow(_loopForegroundWindow) ? _loopForegroundWindow : 0;
			_loopForeignForegroundResolved = true;
		}
		return _loopForeignForegroundWindow;
	}

	private double UpdateHudVisibility(double now, bool windowDragged)
	{
		// Decide delivery after this frame's scene, foreground and all monitor placements are known.
		var previous = (_hud.Kind, _hud.NotificationSource, _hud.Remaining(now) > 0);
		_notifications.ProcessHudQueue(now);
		_notifications.DisposeRetiredIcons();
		double remaining = _hud.Remaining(now);
		bool changed = remaining > 0 && previous != (_hud.Kind, _hud.NotificationSource, true);
		var notification = remaining > 0 && _hud.Kind == HudKind.Notification ? _notifications.CurrentHudNotification : null;
		foreach (var window in _islandWindows)
		{
			// A newly selected HUD can reveal a hidden game island before the loop goes dormant.
			if (changed && window.IsBusyScreen && (window.IsHidden || window.IsFullscreenHudOnly))
				_display.UpdateIslandPlacement(window, windowDragged, _onboarding.TourActive);
			if (remaining > 0 && _hud.Kind == HudKind.InputSwitch)
				window.PanelController.SetInputSwitchWidth(HudPainter.MeasureInputSwitchWidth(window.Renderer, _hud.Message, window.AvailableInputSwitchWidth));
			window.UpdateHud(remaining > 0 && _notifications.CanPresentOn(window, _hud.Kind), _hud.Kind, notification);
		}
		_idleFace.UpdatePetHud(remaining > 0 ? _hud.Kind : null, now);
		return remaining;
	}

	private void AdvanceIslandAnimations(float elapsed)
	{
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden)
				continue;
			// Present the final spring position even if this step settles it.
			if (window.PanelController.IsAnimating) window.NeedsRedraw = true;
			window.AdvanceAnimations(elapsed);
		}
	}

	private void SynchronizeFrameContent(double now, LoopDiagnosticsTracker diagnostics, bool maintenanceInvalidated, bool statsVisible)
	{
		diagnostics.BeginSync();
		_media.TickAudio(now);
		diagnostics.Mark("music");
		_systemStats.UpdateSystemStats(statsVisible, _reminders.IsExpanded);
		if (statsVisible)
		{
			foreach (var window in _islandWindows)
			{
				float width = window.Renderer.OverlayWidth;
				if (width > 0)
					window.PanelController.SetOverlayWidth(Math.Clamp(width, 76f, window.AvailableStageWidth));
			}
		}
		diagnostics.Mark("stats");
		_activity.Tick(now, maintenanceInvalidated);
		diagnostics.Mark("activities");
		_idleFace.UpdateText(now);
		diagnostics.Mark("idle face");
		_settingsCoordinator.PersistActiveCardPanel();
		SurfaceSafetyGuard.UpdateHeartbeat();
		WallpaperSafetyGuard.ExpireStalePlaybackStart();
		_performance.LogPerformanceDiagnostics(now);
		diagnostics.Mark("the rest");
		diagnostics.EndSync();
	}

	private (bool Visible, bool Drew, bool Skipped, bool Animating) RenderIslands(double now, bool battery, LoopDiagnosticsTracker diagnostics, PanelFrame panelFrame, bool redrawAll)
	{
		bool visible = false, drew = false, skipped = false, keepAnimating = false;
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

			var media = _media.Session.Snapshot;
			var clock = DateTimeOffset.Now;
			var hud = BuildHudContent();
			// A previous HUD can still be animating out when a blocked alert arrives.
			hud.Suppressed = !_notifications.CanPresentOn(window, hud.Kind);
			panelFrame.EnsureContent();
			long start = Stopwatch.GetTimestamp();
			bool animating = window.PanelController.IsAnimating || window.Renderer.NeedsRedraw;
			bool wasSlow = window.ScrollPhysics.IsThrottled();
			int steps = PerformanceProfile.GetFrameStepCount(_settings.Motion, window.RefreshRate, battery, window.IsFullscreenOrGame);
			window.CompositionRenderer.SyncInterval = window.ScrollPhysics.GetSubsteps(steps, now, animating);
			_memory.LogMemoryGrowth("before the island's frame");
			panelFrame.Present(window, media, _media.Artwork, hud, clock);
			// A pointer transition can request its first follow-up frame during the draw itself.
			keepAnimating |= window.PanelController.IsAnimating || window.Renderer.NeedsRedraw;
			if (window.Renderer.NeedsAnimationFrame && double.IsPositiveInfinity(_nextAnimatedFrameAt))
				_nextAnimatedFrameAt = now + _display.GetScrollAwareFrameIntervalSeconds();
			_memory.LogMemoryGrowth("the island's frame");
			if ((animating || window.Renderer.NeedsAnimationFrame) && now > 10 && !_altTabRing.IsVisible)
				ObserveFrameRate(window, now, steps, animating, wasSlow);
			else if (wasSlow && !window.ScrollPhysics.IsThrottled())
				AppLogger.Log("Frames: resuming at full rate after idle");
			if (window.CompositionRenderer.LastFrameSkipped)
			{
				skipped = true;
				window.NeedsRedraw = true;
				diagnostics.RecordSkippedFrame();
				continue;
			}
			diagnostics.RecordDrawTime(start);
			_hasRenderedIsland = true;
			StartupProfiler.RecordMilestoneOnce("the island's first frame");
			if (window == _islandWindows[0])
			{
				_liquidMorph.SetIslandBounds(window.GetIslandScreenBounds());
				_liquidMorph.SetIslandWindowHandle(window.Overlay.Handle);
			}
			drew = true;
			diagnostics.RecordPresentation(_uptimeStopwatch.Elapsed.TotalMilliseconds, window, start, _settings.Motion, animating);
		}
		return (visible, drew, skipped, keepAnimating);
	}

	private void ObserveFrameRate(IslandWindow window, double now, int steps, bool animating, bool wasSlow)
	{
		var physics = window.ScrollPhysics;
		double frameMs = window.CompositionRenderer.FrameWorkMs;
		double budgetMs = PerformanceProfile.GetFrameBudgetMs(_settings.Motion, window.RefreshRate, steps,
			window.IsFullscreenOrGame, animating);
		physics.ObserveFrame(frameMs, budgetMs, now, window.CompositionRenderer.LastFrameSkipped);
		if (physics.IsThrottled() == wasSlow)
			return;
		AppLogger.Log(physics.IsThrottled()
			? $"Frames over budget (last: {frameMs:0.0} ms, budget {budgetMs:0.0} ms, skipped={window.CompositionRenderer.LastFrameSkipped}): reducing rate"
			: physics.IsFullRateTrialActive() ? "Frames: trying full rate again" : "Frames are quick again: full rate");
	}

	private void WaitForNextUpdate(double now, bool nearby, double periodicAt, double hudRemaining, bool open, bool activeOverlay)
	{
		double start = _uptimeStopwatch.Elapsed.TotalSeconds;
		double animationAt = Math.Min(_altTabRing.RevealAt, Math.Min(_nextAnimatedFrameAt, _display.NextChromaFrameAt));
		bool quiet = !activeOverlay && !open && !nearby && !_loopLeftDown && _loopCursorValid && _loopCursorVisible &&
			double.IsPositiveInfinity(periodicAt) && double.IsPositiveInfinity(animationAt) &&
			_islandWindows[0].Overlay.HasPointerWake && !_quickSettings.NeedsInputModePoll &&
			_idleFace.Kind != IdleFaceKind.Pet && !_display.HasVisibleFullscreenIsland() && !ScreenshotSessionDetector.NeedsPromptPoll;
		uint delay = FrameScheduling.VisibleIdleDelay(
			nearby,
			hudRemaining > 0 ? Math.Max(0.001, hudRemaining - (start - now)) : 0,
			double.IsFinite(periodicAt) ? periodicAt - start : null,
			_taskbarOverlays.NeedsHiddenTaskbarPointerPoll(),
			_idleFace.GetFrameDelayMs(start),
			_idleFace.GetMediaDelayMs(start),
			_desktopSnow.GetFrameDelayMs(start),
			_taskbarFlyouts.IsFlyoutRegionAdjustmentActive(),
			NextHoverRemaining(start), quiet);
		if (double.IsFinite(animationAt))
			OverlayWindow.WaitForAnimation(Math.Min((animationAt - start) * 1000, delay));
		else
			OverlayWindow.WaitForMessages([], delay);
	}

	// A widget or agent on another display must not repaint a static panel every second.
	internal static bool NeedsClockRedraw(CardPanelController panel) => panel.Mode switch
	{
		IslandMode.Compact => panel.ReduceMotion || panel.PrimaryActivity != IslandActivity.Media ||
			panel.CompanionActivity != IslandActivity.None,
		IslandMode.Expanded => panel.CurrentPanel != CardPanel.Controls,
		IslandMode.Overlay => true,
		_ => false
	};

	private bool NeedsPeriodicUpdate()
	{
		return _focus.IsRunning() || _systemStats.IsIdleOrStatsVisible() || _widgets.HasLiveWidgetPanel() ||
			_agents.HasNonIdleAgentSession() || _audio.IsCallSessionActive || _downloadFolderWatcher.NeedsPolling() ||
			_exportFolderWatcher.NeedsPolling() || _capture.IsRecording ||
			DemoEnvironment.Recording || HasReducedMotionMedia();
	}

	private double? NextHoverRemaining(double now)
	{
		double? remaining = null;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsHidden)
				continue;
			if (window.GetHoverRemainingSeconds(now) is not double value)
				continue;
			remaining = remaining is double current ? Math.Min(current, value) : value;
		}
		return remaining;
	}

	// Raw mouse input is handled by a small worker that only wakes the render loop when the
	// pointer moves in or near an island. The normal idle poll still covers entry while stationary.
	private void UpdatePointerWakeRegions()
	{
		if (_islandWindows.Count == 0)
			return;
		int count = 0;
		bool changed = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsHidden || window.IsFullscreenHudOnly)
				continue;
			PixelRect bounds = window.GetPointerWakeBounds();
			if (count >= _pointerWakeRegions.Length || !_pointerWakeRegions[count].Equals(bounds))
				changed = true;
			count++;
		}
		if (count != _pointerWakeRegions.Length)
			changed = true;
		if (!changed)
		{
			// A recreated primary window can have exactly the same bounds.
			if (count > 0 && !_islandWindows[0].Overlay.HasPointerWake)
				_islandWindows[0].Overlay.SetPointerWakeRegions(_pointerWakeRegions);
			return;
		}
		var regions = new PixelRect[count];
		int index = 0;
		foreach (IslandWindow window in _islandWindows)
			if (!window.IsHidden && !window.IsFullscreenHudOnly)
				regions[index++] = window.GetPointerWakeBounds();
		_pointerWakeRegions = regions;
		_islandWindows[0].Overlay.SetPointerWakeRegions(regions);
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
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden)
				continue;
			var panel = window.PanelController;
			if (window.NeedsRedraw || panel.IsAnimating || window.Renderer.NeedsRedraw ||
				(panel.Mode == IslandMode.Expanded && panel.CurrentPanel == CardPanel.Call && _audio.IsCallSessionActive))
				return true;
		}
		return false;
	}

	private static bool ShowsMedia(CardPanelController controller) =>
		(controller.Mode == IslandMode.Compact && controller.PrimaryActivity == IslandActivity.Media) ||
		(controller.Mode == IslandMode.Expanded && controller.CurrentPanel == CardPanel.Media);

	private bool HasReducedMotionMedia()
	{
		if (!_media.Session.Snapshot.IsPlaying) return false;
		foreach (var window in _islandWindows)
			if (!window.IsHidden && window.PanelController.ReduceMotion && ShowsMedia(window.PanelController)) return true;
		return false;
	}

	// Timed effects must also advance while a bar or another monitor is presenting at vsync.
	private void TickAnimatedIslands(double now)
	{
		bool playing = _media.Session.Snapshot.IsPlaying;
		bool active = false;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden) continue;
			var panel = window.PanelController;
			if (!window.Renderer.NeedsAnimationFrame && !(playing && !panel.ReduceMotion && ShowsMedia(panel))) continue;
			if (!active && !FrameScheduling.AdvanceAnimation(ref _nextAnimatedFrameAt, now, _display.GetScrollAwareFrameIntervalSeconds()))
				return;
			active = true;
			window.NeedsRedraw = true;
		}
		if (!active) _nextAnimatedFrameAt = double.PositiveInfinity;
	}

	private uint GetDormantWaitDelay(double now)
	{
		return FrameScheduling.DormantDelay(
			_taskbarOverlays.NeedsHiddenTaskbarPointerPoll(),
			_focus.IsRunning(),
			_hud.Remaining(now));
	}

	internal HudContent BuildHudContent()
	{
		string message = _hud.Kind is HudKind.Charging or HudKind.Unplugged or HudKind.LowBattery
			? _power.BatteryDetail : _hud.Message;
		var notices = _notifications.HudNotices;
		var volumeApp = _hud.VolumeApp;
		return new HudContent(_hud.Kind, volumeApp?.App.Volume ?? _audio.VolumeSnapshot, _power.Snapshot,
			_displayBrightnessController.Snapshot, _connectivity.ConnectedBluetoothDevice, notices.Current, message,
			_clipboard.ScreenColour, _quickSettings.LastLockChange, notices.Index, notices.Count)
		{
			InputBadge = _hud.InputBadge,
			VolumeAppName = volumeApp?.App.Name,
			VolumeAppIcon = volumeApp is { } app ? _taskbarOverlays.ShellHost?.ShellState.AppIcons.GetValueOrDefault(app.Key) : null
		};
	}
}
