using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Motion;
using Glimbar.Core.Notifications;
using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Display;

internal sealed class DisplayCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly List<IslandWindow> _islandWindows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IslandMetrics _islandMetrics;
	private bool _hiddenByUser;
  private readonly SettingsCoordinator _settingsCoordinator;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly TaskbarGuard _taskbarGuard;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly GraphicsRecoveryCoordinator _graphicsRecovery;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly PowerCoordinator _power;
	private readonly NotificationCoordinator _notifications;
	private readonly HudCoordinator _hud;
	private readonly CaptureCoordinator _capture;
	private readonly ShelfCoordinator _shelf;
	private readonly ControlListCoordinator _controlList;
	private readonly RemindersCoordinator _reminders;
	private readonly FocusTimerCoordinator _focus;
	private readonly DemoCoordinator _demo;
	private readonly MediaCoordinator _media;
  private readonly ShareSheetService _shareSheet;
  private readonly CardRecorderCoordinator _cardRecorder;
	// Built later in composition; they are only used once the lifecycle creates and runs the windows.
	private RedrawRequest _redraw = null!;
	private PanelClickRouter _panelClicks = null!;
	private PanelCoordinator _panelCoordinator = null!;
	private LifecycleCoordinator _lifecycle = null!;

	private bool _chromaOnDesktopWidgets;
	private double _nextChromaFrameAt;
	private double _nextChromaPauseCheckAt;
	private bool _chromaPaused;

	private readonly DisplayRecovery _displayRecovery = new();
	private readonly Dictionary<IslandWindow, string> _secondaryDisplays = new();
	private double _displayRetryDelay;
	private int _displayRebuildFailures;
	private readonly ScreenLayoutCache _islandScreenFacts = new ScreenLayoutCache();

	private AppRuleSet _appRuleSet = AppRuleSet.Empty;
	private IReadOnlyList<AppRule>? _appRules;
	private bool _fullscreenHintActive;
	private bool _exclusiveHintShown;

	private AppSettings _settings => _settingsStore.Current;
	internal bool HiddenByUser { get => _hiddenByUser; set => _hiddenByUser = value; }

	internal DisplayCoordinator(
		RuntimeSettingsStore settingsStore,
		List<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
		IslandMetrics islandMetrics,
    SettingsCoordinator settingsCoordinator,
    TaskbarOverlayCoordinator taskbarOverlays,
    TaskbarGuard taskbarGuard,
		DisplayBrightnessController displayBrightnessController,
		GraphicsRecoveryCoordinator graphicsRecovery,
		DesktopWidgetCoordinator desktopWidgets,
		SystemStatsCoordinator systemStats,
		PowerCoordinator power,
		NotificationCoordinator notifications,
		HudCoordinator hud,
		CaptureCoordinator capture,
		ShelfCoordinator shelf,
		ControlListCoordinator controlList,
		RemindersCoordinator reminders,
		FocusTimerCoordinator focus,
		DemoCoordinator demo,
		MediaCoordinator media,
    ShareSheetService shareSheet,
    CardRecorderCoordinator cardRecorder)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_uptimeStopwatch = uptimeStopwatch;
		_islandMetrics = islandMetrics;
    _settingsCoordinator = settingsCoordinator;
    _taskbarOverlays = taskbarOverlays;
    _taskbarGuard = taskbarGuard;
		_displayBrightnessController = displayBrightnessController;
		_graphicsRecovery = graphicsRecovery;
		_desktopWidgets = desktopWidgets;
		_systemStats = systemStats;
		_power = power;
		_notifications = notifications;
		_hud = hud;
		_capture = capture;
		_shelf = shelf;
		_controlList = controlList;
		_reminders = reminders;
		_focus = focus;
		_demo = demo;
		_media = media;
    _shareSheet = shareSheet;
    _cardRecorder = cardRecorder;
	}

	internal void AttachCollaborators(
		RedrawRequest redraw,
		PanelClickRouter panelClicks,
		PanelCoordinator panelCoordinator,
		LifecycleCoordinator lifecycle)
	{
		_redraw = redraw;
		_panelClicks = panelClicks;
		_panelCoordinator = panelCoordinator;
		_lifecycle = lifecycle;
	}

	internal bool ChromaActive => _nextChromaFrameAt > 0;

	internal double NextChromaFrameAt => ChromaActive ? _nextChromaFrameAt : double.PositiveInfinity;

	internal bool ChromaOnDesktopWidgets => _chromaOnDesktopWidgets;

	internal void ScheduleDisplayRebuild()
	{
		if (_displayRecovery.Schedule()) InvalidateIsland();
	}

	internal void ScheduleResume()
	{
		_nextChromaPauseCheckAt = 0;
		DisplayPixelGeometry.InvalidateCache();
		if (_displayRecovery.Schedule(resume: true)) InvalidateIsland();
	}

	internal void TickDisplayChanges(double now)
	{
		if (_displayRecovery.TryTake(now, out bool force))
			RebuildIslandLayout(true, skipUnchanged: !force);
	}

	internal AppRuleSet AppRuleSet
	{
		get
		{
			var rules = _settings.AppRules;
			if (rules != _appRules)
			{
				_appRules = rules;
				_appRuleSet = new AppRuleSet(rules.Select(rule => new AppRuleCriteria(
					rule.Process, (RuleBehaviour)rule.Behaviour, rule.ExecutablePath, rule.Publisher,
					rule.WindowClass, rule.MonitorId)));
			}
			return _appRuleSet;
		}
	}

	internal void TickAnimationClock(double nowSeconds)
	{
		double next = _nextChromaFrameAt;
		_nextChromaFrameAt = 0;
		_chromaOnDesktopWidgets = false;
		if (_islandWindows.Count == 0 || _islandWindows[0].Renderer.Theme.Chroma is null)
		{
			return;
		}
		IslandClock.SetPaused(_islandWindows[0].PanelController.ReduceMotion);
		IslandClock.FrameIntervalSeconds = GetAnimationClockFrameIntervalSeconds();
		if (IslandClock.IsPaused())
		{
			return;
		}
		if (nowSeconds >= _nextChromaPauseCheckAt)
		{
			_nextChromaPauseCheckAt = nowSeconds + 2.0;
			_chromaPaused = SystemActionService.IsSessionLocked();
		}
		if (_chromaPaused)
		{
			return;
		}
		// Desktop widgets schedule their own one-shot wake, independently of the island and bar.
		_chromaOnDesktopWidgets = _desktopWidgets.HasBackdropTiles;
		bool due = FrameScheduling.AdvanceAnimation(ref next, nowSeconds, IslandClock.FrameIntervalSeconds);
		foreach (TaskbarOverlayController overlay in _taskbarOverlays.GetTaskbarOverlays())
		{
			if (!overlay.IsVisibleOrRevealing() || overlay.IsHidden()) continue;
			_nextChromaFrameAt = next;
			if (due) overlay.NeedsRedraw = true;
		}
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsHidden || window.IsFullscreenOrGame) continue;
			_nextChromaFrameAt = next;
			if (due) window.NeedsRedraw = true;
		}
	}

	private double GetAnimationClockFrameIntervalSeconds()
	{
		if (!global::Glimbar.Core.Media.Lyrics.PerformanceProfile.IsLowRefreshProfile(_settings.Motion, IsOnBatteryPower()))
		{
			return 1.0 / 30.0;
		}
		return 0.05;
	}

	internal double GetScrollAwareFrameIntervalSeconds()
	{
		double interval = global::Glimbar.Core.Media.Lyrics.PerformanceProfile.GetFrameInterval(_settings.Motion, HasVisibleFullscreenIsland());
		if (interval >= 1.0 / 30.0) return interval;
		bool throttled = false;
		foreach (var window in _islandWindows)
		{
			if (window.IsHidden) continue;
			if (!window.ScrollPhysics.IsThrottled()) return interval;
			throttled = true;
		}
		return throttled ? 1.0 / 30.0 : interval;
	}

	internal bool HasVisibleFullscreenIsland()
	{
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (islandWindow.IsFullscreenOrGame && !islandWindow.IsHidden)
				return true;
		}
		return false;
	}

	internal bool HasForegroundFullscreenContent()
	{
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (islandWindow.IsFullscreenOrGame && islandWindow.ForegroundWatcher.IsForegroundGameOrWindowOwner())
				return true;
		}
		return false;
	}

	internal bool CanRevealFullscreenHud(HudKind kind, NotificationSourceKind? source)
	{
		if (_hiddenByUser)
			return false;
		if (kind == HudKind.Reminder && !_reminders.IsRevealingAt(_uptimeStopwatch.Elapsed.TotalSeconds))
			return false;
		var targets = FullscreenHudTargets();
		return targets.Available && FullscreenHudPolicy.CanOverrideFullscreen(kind, source, targets.AllowAlerts);
	}

	internal (bool Available, bool AllowAlerts) FullscreenHudTargets()
	{
		bool available = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (!window.IsBusyScreen || window.IsSnapSuppressed)
				continue;
			string monitorDevice = Win32NativeApi.GetMonitorDeviceName(window.Monitor);
			if (ProcessRuleMatcher.Resolve(AppRuleSet, window.ForegroundWatcher, monitorDevice) == RuleBehaviour.Hide)
				continue;
			if (window.AllowsFullscreenAlerts(_settings)) return (true, true);
			available = true;
		}
		return (available, false);
	}

	internal bool IsOnBatteryPower()
	{
		PowerSnapshot powerSnapshot = _power.Snapshot;
		if (powerSnapshot.HasBattery)
		{
			return !powerSnapshot.OnAc;
		}
		return false;
	}

	internal void UpdateIslandPlacement(IslandWindow window, bool windowDragged, bool tourActive = false)
	{
		Occlusion occlusion = window.CurrentOcclusion;
		string monitorDevice = Win32NativeApi.GetMonitorDeviceName(window.Monitor);
		RuleBehaviour? ruleBehaviour = ProcessRuleMatcher.Resolve(AppRuleSet, window.ForegroundWatcher,
			monitorDevice);
		bool isFullscreen = occlusion == Occlusion.Fullscreen;
		// Manual game mode also puts a strip on free desktops. Don't treat those as games.
		window.IsGame = window.ForegroundWatcher.ForegroundIsGame || window.ForegroundWatcher.ExclusiveFullscreen ||
			ruleBehaviour == RuleBehaviour.Game || (_settings.SceneMode == "game" && isFullscreen);
		if (_settings.ActiveScene == "presentation") ruleBehaviour = RuleBehaviour.Hide;
		else if (_settings.SceneMode == "game") ruleBehaviour ??= RuleBehaviour.Game;
		window.IsFullscreenOrGame = isFullscreen || ProcessRuleMatcher.ShouldHide(ruleBehaviour, window.ForegroundWatcher);
		bool hasOverlayItems = OverlayStripMetrics.HasAnyItem(_settings.OverlayItems);
		double nowSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		bool hudActive = _hud.Remaining(nowSeconds) > 0 ||
			(!window.IsHidden && (window.PanelController.Mode == IslandMode.Hud || window.PanelController.HudProgress > 0.001f));
		bool reminderCanReveal = _hud.Kind != HudKind.Reminder || _reminders.IsRevealingAt(nowSeconds);
		bool transientHud = hudActive && reminderCanReveal &&
			_notifications.CanPresentOn(window, _hud.Kind) &&
			FullscreenHudPolicy.CanOverrideFullscreen(_hud.Kind, _hud.NotificationSource, window.AllowsFullscreenAlerts(_settings));
		Placement placement = global::Glimbar.Core.Security.PlacementResolver.Resolve(new PlacementFacts(occlusion switch
		{
			Occlusion.Fullscreen => Cover.Fullscreen,
			Occlusion.Covered => Cover.Covered,
			_ => Cover.None,
		}, ruleBehaviour, window.ForegroundWatcher.ForegroundIsGame, window.ForegroundWatcher.ExclusiveFullscreen, _settings.GamerOverlay, hasOverlayItems, _settings.GameStripEverywhere, _settings.HideInFullscreen, _hiddenByUser, _settings.GameStripFullscreen, window.ForegroundWatcher.ForegroundIsFullscreen, transientHud));
		bool overlayActive = placement.Overlay;
		if (_demo.Mode == "strip")
		{
			overlayActive = hasOverlayItems;
		}
		window.PanelController.SetOverlayActive(overlayActive);
		window.UpdateOverlayPlacement(overlayActive, _settings, nowSeconds, isFullscreen);
		window.SetBackdropSuspended(!global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.IsGlassActive(global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.ParseBackground(_settings.GameStripBackground), overlayActive, window.IsFullscreenOrGame));
		if (window.Renderer.UseSlimSurface != window.IsFullscreenOrGame)
		{
			window.Renderer.UseSlimSurface = window.IsFullscreenOrGame;
			window.NeedsRedraw = true;
		}
		window.PanelController.SetForceSlim(placement.ForceSlim);
		// "Always slim strip" behaves like a resting covered state: HUDs, the game overlay,
		// hidden-until-hover and the fullscreen hide path keep their existing precedence.
		window.PanelController.SetCovered(placement.Covered || _settings.MinimalStrip);
		bool snapFlyoutOverhead = window.UpdateSnapFlyoutOverhead(windowDragged, _uptimeStopwatch.Elapsed.TotalSeconds);
		window.SetFullscreenHudOnly(placement.HudOnly && !tourActive);
		window.SetHidden(placement.Hide || tourActive);
		window.SetSnapSuppressed(snapFlyoutOverhead);
		window.ApplyHoverSettings(_settings.HoverDelayMs, _settings.SlimHoverDelayMs, _settings.OverlayHoverDelayMs);
		window.SetControlAvoidanceActive(_settings.AvoidWindowControls && !placement.Hide && !window.IsSnapSuppressed
			&& window.Renderer.Side == IslandSide.Top && !window.PanelController.IsNotchShape);
		if (window.SyncRestingPlacement(_settings, windowDragged, _uptimeStopwatch.Elapsed.TotalSeconds))
			window.Reposition(window.Monitor, _settings.ForMonitor(monitorDevice));
		if (placement.Hide)
			_fullscreenHintActive = false;
		else
			HandleFullscreenTaskbarHint(window, isFullscreen);
	}

	private void HandleFullscreenTaskbarHint(IslandWindow window, bool fullscreen)
	{
		if (_exclusiveHintShown || _settings.HasSeenExclusiveHint || !_settings.GamerOverlay)
		{
			return;
		}
		if (fullscreen && window.ForegroundWatcher.ExclusiveFullscreen)
		{
			_fullscreenHintActive = true;
		}
		else if (!fullscreen && _fullscreenHintActive)
		{
			_fullscreenHintActive = false;
			_exclusiveHintShown = true;
			AppSettings settings = _settings with { };
			settings.HasSeenExclusiveHint = true;
			_settingsStore.Replace(settings);
			_hud.RunAfterDelay(800, () =>
			{
				_notifications.Show(GlimbarLocalization.Translate("Game strip not showing?"), GlimbarLocalization.Translate("Set the game to borderless or windowed fullscreen."), null, _islandMetrics.HudSeconds + 6f, NoticeGlyph.Warning);
			});
		}
	}

	internal static float ComputeOverlayStripWidth(AppSettings settings, IslandWindow window)
	{
		bool showPeriod = !TimeFormatSetting.Uses24HourClock(TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		float width = OverlayStripMetrics.MeasureWidth(settings.OverlayItems, false, false, showPeriod, settings.OverlayBars);
		return window.AvailableStageWidth > 0 ? Math.Min(window.AvailableStageWidth, width) : width;
	}

	internal void CreateIslandWindows()
	{
		var monitors = Win32NativeApi.EnumerateMonitors();
		if (monitors.Count == 0) throw new InvalidOperationException("No monitors found.");

		var facts = TaskbarOverlayCoordinator.CollectScreenFacts(monitors);
		int primary = Win32NativeApi.FindMonitorIndex(monitors, _settings.Monitor);
		AddIslandWindow(monitors[primary], facts[primary], true);
		if (_settings.AllMonitors)
		{
			for (int index = 0; index < monitors.Count; index++)
				if (index != primary) AddIslandWindow(monitors[index], facts[index], false);
		}
		_islandScreenFacts.Capture(facts);
	}

	private void AddIslandWindow(MonitorInfo monitor, ScreenFacts screen, bool primary)
	{
		IslandWindow window = new IslandWindow(_islandMetrics, monitor, primary, primary ? null : _islandWindows[0].ForegroundWatcher);
		try
		{
			InitializeIslandWindow(window, screen.Device);
		}
		catch
		{
			try
			{
				window.Dispose();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Half-built island: " + exception.Message);
			}
			throw;
		}
		window.SetScreenshotSessionActive(_capture.ScreenshotSessionActive);
		_islandWindows.Add(window);
		// Resolving yesterday's bounds against today's desktop can return a different monitor.
		if (!primary) _secondaryDisplays.Add(window, MonitorKey(screen));
		window.SetExcludedFromCapture(_capture.CaptureExclusionEnabled);
	}

	private void InitializeIslandWindow(IslandWindow window, string device)
	{
		window.Initialize(_settings.ForMonitor(device));
		window.Overlay.DpiChanged += _ => ScheduleDisplayRebuild();
		window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settings.IdlePet));
		if (window.IsPrimary)
		{
			window.ForegroundWatcher.ForegroundChanged += () =>
			{
				_capture.RefreshScreenshotSession(force: true);
				if (_settings.DesktopWidgets.Count != 0) _desktopWidgets.RequestWidgetVisibilityCheck();
			};
		}
		window.ForegroundWatcher.OcclusionChanged += _ =>
		{
			if (_settings.DesktopWidgets.Count != 0) _desktopWidgets.RequestWidgetVisibilityCheck();
		};
		window.HitClicked += _panelClicks.HandleIslandClick;
		window.HitDragged += _panelCoordinator.HandlePointerDrag;
		window.CompactActivityDismissed += (target, activity) =>
		{
			if (target.PanelController.DismissActivity(activity))
			{
				target.NeedsRedraw = true;
			}
		};
		window.MouseWheel += _panelCoordinator.HandleIslandMouseWheel;
		window.NoticeSwiped += (_, direction) => _notifications.Swipe(direction);
		window.CanSwipeNotice = _notifications.CanMoveHudSelection;
		window.HorizontalMouseWheel += _panelCoordinator.HandleIslandWheelScroll;
		window.ShelfItemDragStarted += (_, visibleIndex) => _shelf.StartItemDrag(visibleIndex);
		window.CaptureCardDragStarted += (sourceWindow, index) => _capture.StartCardDrag(sourceWindow.PanelController.ActiveCaptureKind, index);
		window.WidgetDragStarted += _desktopWidgets.PlaceDesktopWidget;
		window.RightClicked += target =>
		{
			if (_settings.NotificationMuteMenu && target.GetPointerHit() is { Kind: IslandHit.Tab, Index: (int)CardPanel.Notifications }
				&& Win32NativeApi.GetCursorPos(out var point))
			{
				var mute = _notifications.MuteMenu(TaskbarActivator.GetForeignForegroundWindow());
				_taskbarOverlays.Menu.ShowTaskbarPopupMenu(mute.Items, mute.Select, point);
				return;
			}
			if (!_capture.TrySelectCaptureCard(target) && !_controlList.HandleControlsPanelHit(target))
				_shelf.HandleItemClick(target);
		};
		window.CanLongPress = _controlList.IsControlListHit;
		window.HitLongPressed += (_, hit) => _controlList.Open(_controlList.MapIslandHitToControlListKind(hit.Kind));
		window.ControlListDragged += _controlList.SmoothScroll;

    var theme = ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
		SettingsPreferencesCoordinator.ApplyRendererPreferences(window.Renderer, _settings, theme);
		window.SetAcrylicEnabled(window.Renderer.Theme.Acrylic);
    window.Renderer.ShareSheetAvailable = _shareSheet.IsAvailable;
		window.SetHoverDelays(global::Glimbar.Core.Media.Lyrics.HoverDelays.FromMilliseconds(
			_settings.HoverDelayMs, _settings.SlimHoverDelayMs, _settings.OverlayHoverDelayMs));
		_lifecycle.ApplyAccessibilitySettings(window);
		SettingsPreferencesCoordinator.ApplyPanelGeometry(window.PanelController, _settings);
		SettingsPreferencesCoordinator.ApplyPanelAvailability(window.PanelController, _settings, _demo.Mode == "agents", _demo.Mode == "proxy");
		InitializePanelState(window);
	}

	private void InitializePanelState(IslandWindow window)
	{
		CardPanelController controller = window.PanelController;
		CardPanel lastPanel = (Enum.TryParse<CardPanel>(_settings.LastPanel, out var result) ? result : CardPanel.Media);
    _settingsCoordinator.TrackActiveCardPanel(lastPanel);
		controller.LastPanel = lastPanel;
		controller.SetOverlayWidth(ComputeOverlayStripWidth(_settings, window));
		var media = _media.Session.Snapshot;
		controller.SetCompactMediaTitleWidth(window.Renderer.MeasureCompactMediaWidth(media, controller.CompactArtworkInset));
		controller.SetMediaSessionAvailable(media.HasSession);
		controller.SetMediaPlaying(media.HasSession && media.IsPlaying);
		controller.SetFocusTimerActive(_focus.IsActive());
		controller.UpdateWidgetColumnCount(_reminders.WidgetColumnCount);
		controller.SetTickerStripVisible(global::Glimbar.Core.Widgets.Data.PriceAlert.Parse(_settings.TickerSymbols).Symbols.Length > 0);
	}

	internal void RebuildIslandLayout(bool fullRebuild, bool skipUnchanged = false)
	{
		bool restoring = false;
		try
		{
			List<MonitorInfo> list = Win32NativeApi.EnumerateMonitors();
			if (list.Count == 0)
			{
				RecordDisplayRebuildFailure(null);
				return;
			}
			List<ScreenFacts> screenFacts = TaskbarOverlayCoordinator.CollectScreenFacts(list);
			if (fullRebuild)
			{
				// Even an unchanged layout may signal a graphics adapter handoff.
				_graphicsRecovery.RequestGraphicsAdapterRecheck();
				bool unchanged = skipUnchanged && _displayRebuildFailures == 0 && _islandScreenFacts.IsUnchanged(screenFacts)
					&& _islandWindows.All(window => window.RefreshRate == Win32NativeApi.GetWindowRefreshRate(window.Overlay.Handle));
				// The bar may still be missing a secondary surface even if every island is ready.
				_taskbarOverlays.TickTaskbarGuard(screenFacts, refreshBounds: !unchanged);
				if (unchanged) return;
				_graphicsRecovery.ArmRepeat(_uptimeStopwatch.Elapsed.TotalSeconds);
				ScreenCaptureService.ResetCaptureBackends();
				_taskbarGuard.NotifyDisplayChanged();
			}
			restoring = true;
			if (_settings.DesktopWidgets.Count != 0) _desktopWidgets.Restore();
			_displayBrightnessController.ScanMonitors(true);
			int monitorIndex = Win32NativeApi.FindMonitorIndex(list, _settings.Monitor);
			NativeRect monitorBounds = list[monitorIndex].Bounds;
			if (fullRebuild)
			{
				AppLogger.Log($"Display changed: the island's screen is {monitorBounds.Right - monitorBounds.Left}x{monitorBounds.Bottom - monitorBounds.Top} at ({monitorBounds.Left},{monitorBounds.Top}), {list.Count} screen(s)");
			}
			string device = screenFacts[monitorIndex].Device;
			_islandWindows[0].Reposition(list[monitorIndex], _settings.ForMonitor(device));
			_displayBrightnessController.SetTargetMonitor(device);
			_islandScreenFacts.Invalidate();
			var remaining = new List<IslandWindow>(_islandWindows.Skip(1));
			bool allWindowsReady = true;
			if (_settings.AllMonitors)
			{
				for (int otherIndex = 0; otherIndex < list.Count; otherIndex++)
				{
					if (otherIndex == monitorIndex)
						continue;
					ScreenFacts screen = screenFacts[otherIndex];
					string key = MonitorKey(screen);
					int match = remaining.FindIndex(item => _secondaryDisplays[item] == key);
					if (match >= 0)
					{
						IslandWindow existing = remaining[match];
						remaining.RemoveAt(match);
						existing.Reposition(list[otherIndex], _settings.ForMonitor(screen.Device));
					}
					else
					{
						allWindowsReady &= TryAddIslandWindow(list[otherIndex], screen);
					}
				}
			}
			if (!allWindowsReady)
			{
				RecordDisplayRebuildFailure((Exception?)null);
				return;
			}
			foreach (IslandWindow stale in remaining)
			{
				stale.Dispose();
				_secondaryDisplays.Remove(stale);
				_islandWindows.Remove(stale);
			}
			_islandScreenFacts.Capture(screenFacts);
			_displayRebuildFailures = 0;
			_displayRetryDelay = 0.0;
		}
		catch (Exception exception)
		{
			RecordDisplayRebuildFailure(exception);
		}
		finally
		{
			if (restoring)
			{
				_desktopWidgets.ResetVisibilityCheck();
				_redraw.Request();
			}
		}
	}

	private static string MonitorKey(ScreenFacts screen) =>
		screen.Device.Length != 0 ? screen.Device : $"{screen.Left},{screen.Top},{screen.Right},{screen.Bottom}";

	private void RecordDisplayRebuildFailure(Exception? exception)
	{
		_displayRebuildFailures++;
		_displayRetryDelay = ((_displayRetryDelay <= 0.0) ? 1.0 : Math.Min(30.0, _displayRetryDelay * 2.0));
		_displayRecovery.RetryAt(_uptimeStopwatch.Elapsed.TotalSeconds + _displayRetryDelay);
		if (_displayRebuildFailures == 1 || _displayRebuildFailures % 10 == 0)
		{
			AppLogger.Log($"Display rebuild failed ({_displayRebuildFailures} in a row), trying again in {_displayRetryDelay:0} s" + ((exception == null) ? "" : (": " + exception)));
		}
	}

	private bool TryAddIslandWindow(MonitorInfo monitor, ScreenFacts screen)
	{
		try
		{
			AddIslandWindow(monitor, screen, false);
			return true;
		}
		catch (Exception exception)
		{
			int failureCount = _displayRebuildFailures + 1;
			if (RepeatedEventLog.ShouldWrite(failureCount))
			{
				AppLogger.Log($"Island for a monitor could not be built (rebuild {failureCount}): " + ((failureCount == 1) ? exception.ToString() : exception.Message));
			}
			return false;
		}
	}

	internal void ForEachCardPanel(Action<CardPanelController> action)
	{
		foreach (IslandWindow item in _islandWindows)
		{
			action(item.PanelController);
		}
	}

	internal void SetReminderSubtitle(string subtitle)
	{
		foreach (IslandWindow window in _islandWindows)
			window.Renderer.ReminderSubtitle = subtitle;
	}

	internal void InvalidateIsland()
	{
		_redraw.Request();
		RedrawPrimaryIsland();
	}

	internal void RedrawPrimaryIsland()
	{
		if (_islandWindows.Count > 0)
		{
			_islandWindows[0].Overlay.PostWakeMessage();
		}
	}
}
