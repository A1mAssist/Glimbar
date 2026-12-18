using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Formatting;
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
	private readonly Func<double> _nowSeconds;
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
	private readonly Action _requestRedraw;
	private readonly Action<IslandWindow, Hit, float, float> _handleIslandClick;
	private readonly Action<IslandWindow, Hit, float, float> _handlePointerDrag;
	private readonly Action<IslandWindow, int> _handleIslandMouseWheel;
	private readonly Action<IslandWindow, int> _handleIslandWheelScroll;
  private readonly CardRecorderCoordinator _cardRecorder;
	private readonly Action<IslandRenderer, AppSettings, ThemePalette> _applyRendererPreferences;
	private readonly Action<CardPanelController, AppSettings> _applyPanelGeometry;
	private readonly Action<IslandWindow> _applyAccessibilitySettings;
	private readonly Func<List<ScreenFacts>> _collectScreenFacts;

	private readonly List<TaskbarOverlayController> _chromaTaskbars = new();

	private bool _chromaActive;
	private bool _chromaOnIslandOrBar;
	private bool _chromaOnDesktopWidgets;
	private double _nextChromaFrameAt;
	private double _nextChromaPauseCheckAt;
	private bool _chromaPaused;

	private bool _displayRebuildPending;
	private double _displayRebuildAt;
	private double _displayRetryDelay;
	private int _displayRebuildFailures;
	private double _monitorRecheckAt = -1.0;
	private readonly ScreenLayoutCache _islandScreenFacts = new ScreenLayoutCache();

	private ProcessRuleSet _processRuleSet = global::Glimbar.Core.Security.ProcessRuleSet.Empty;
	private IReadOnlyList<AppRule>? _appRules;
	private bool _fullscreenHintActive;
	private bool _exclusiveHintShown;

	private AppSettings _settings => _settingsStore.Current;
	internal bool HiddenByUser { get => _hiddenByUser; set => _hiddenByUser = value; }

	internal DisplayCoordinator(
		RuntimeSettingsStore settingsStore,
		List<IslandWindow> islandWindows,
		Func<double> nowSeconds,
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
		Action requestRedraw,
		Action<IslandWindow, Hit, float, float> handleIslandClick,
		Action<IslandWindow, Hit, float, float> handlePointerDrag,
		Action<IslandWindow, int> handleIslandMouseWheel,
		Action<IslandWindow, int> handleIslandWheelScroll,
    CardRecorderCoordinator cardRecorder,
		Action<IslandRenderer, AppSettings, ThemePalette> applyRendererPreferences,
		Action<CardPanelController, AppSettings> applyPanelGeometry,
		Action<IslandWindow> applyAccessibilitySettings,
		Func<List<ScreenFacts>> collectScreenFacts)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_nowSeconds = nowSeconds;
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
		_requestRedraw = requestRedraw;
		_handleIslandClick = handleIslandClick;
		_handlePointerDrag = handlePointerDrag;
		_handleIslandMouseWheel = handleIslandMouseWheel;
		_handleIslandWheelScroll = handleIslandWheelScroll;
    _cardRecorder = cardRecorder;
		_applyRendererPreferences = applyRendererPreferences;
		_applyPanelGeometry = applyPanelGeometry;
		_applyAccessibilitySettings = applyAccessibilitySettings;
		_collectScreenFacts = collectScreenFacts;
	}

  private IEnumerable<TaskbarOverlayController> TaskbarOverlays()
  {
    if (_taskbarOverlays.PrimaryOverlay is { } primary)
      yield return primary;
    foreach (TaskbarOverlayController secondary in _taskbarOverlays.SecondaryOverlays)
      yield return secondary;
  }

	internal bool ChromaActive => _chromaActive;

	internal bool ChromaOnIslandOrBar => _chromaOnIslandOrBar;

	internal bool ChromaOnDesktopWidgets => _chromaOnDesktopWidgets;

	internal bool DisplayRebuildPending
	{
		get => _displayRebuildPending;
		set => _displayRebuildPending = value;
	}

	internal double DisplayRebuildAt
	{
		get => _displayRebuildAt;
		set => _displayRebuildAt = value;
	}

	internal double MonitorRecheckAt
	{
		get => _monitorRecheckAt;
		set => _monitorRecheckAt = value;
	}

	internal ProcessRuleSet ProcessRuleSet
	{
		get
		{
			var rules = _settings.AppRules;
			if (rules != _appRules)
			{
				_appRules = rules;
				_processRuleSet = new ProcessRuleSet(rules.Select(rule => ((string?)rule.Process, (RuleBehaviour)rule.Behaviour)));
			}
			return _processRuleSet;
		}
	}

	private double GetNextAnimationIntervalSeconds()
	{
		if (!_systemStats.IsMediaVisibleWithMotionSetting(false))
		{
			bool animationFrameNeeded = false;
			foreach (IslandWindow islandWindow in _islandWindows)
			{
				if (!islandWindow.IsHidden && islandWindow.Renderer.NeedsAnimationFrame)
				{
					animationFrameNeeded = true;
					break;
				}
			}
			if (!animationFrameNeeded)
			{
				if (!_chromaActive || _chromaOnIslandOrBar)
					return GetAnimationClockFrameIntervalSeconds();
				return 1.0 / 12.0;
			}
		}
		return GetScrollAwareFrameIntervalSeconds();
	}

	internal void TickAnimationClock(double nowSeconds)
	{
		_chromaActive = (_chromaOnIslandOrBar = (_chromaOnDesktopWidgets = false));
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
		var list = _chromaTaskbars;
		list.Clear();
    foreach (TaskbarOverlayController overlay in TaskbarOverlays())
		{
			if (overlay.IsVisibleOrRevealing() && !overlay.IsHidden()) list.Add(overlay);
    }
		bool shownIsland = false;
		if (list.Count == 0)
			foreach (IslandWindow islandWindow in _islandWindows)
				if (!islandWindow.IsHidden && !islandWindow.IsFullscreenOrGame) { shownIsland = true; break; }
		_chromaOnIslandOrBar = list.Count > 0 || shownIsland;
		_chromaOnDesktopWidgets = _desktopWidgets.HasBackdropTiles;
		_chromaActive = _chromaOnIslandOrBar || _chromaOnDesktopWidgets;
		if (list.Count == 0 || nowSeconds < _nextChromaFrameAt - 0.002)
		{
			return;
		}
		_nextChromaFrameAt = Math.Max(_nextChromaFrameAt + GetAnimationClockFrameIntervalSeconds(), nowSeconds);
		foreach (TaskbarOverlayController item in list)
		{
			item.NeedsRedraw = true;
		}
	}

	internal double GetAnimationClockFrameIntervalSeconds()
	{
		if (!global::Glimbar.Core.Media.Lyrics.PerformanceProfile.IsLowRefreshProfile(_settings.Motion, IsOnBatteryPower()))
		{
			return 1.0 / 30.0;
		}
		return 0.05;
	}

	internal double GetScrollAwareFrameIntervalSeconds()
	{
		if (!_islandWindows[0].ScrollPhysics.IsThrottled())
		{
			return global::Glimbar.Core.Media.Lyrics.PerformanceProfile.GetFrameInterval(_settings.Motion, HasVisibleFullscreenIsland());
		}
		return Math.Max(global::Glimbar.Core.Media.Lyrics.PerformanceProfile.GetFrameInterval(_settings.Motion, HasVisibleFullscreenIsland()), 1.0 / 30.0);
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

	internal bool IsOnBatteryPower()
	{
		PowerSnapshot powerSnapshot = _power.Snapshot;
		if (powerSnapshot.HasBattery)
		{
			return !powerSnapshot.OnAc;
		}
		return false;
	}

	internal void UpdateIslandPlacement(IslandWindow window, bool windowDragged)
	{
		Occlusion occlusion = window.CurrentOcclusion;
		RuleBehaviour? ruleBehaviour = ProcessRuleMatcher.Resolve(ProcessRuleSet, window.ForegroundWatcher);
		bool isFullscreen = occlusion == Occlusion.Fullscreen;
		window.IsFullscreenOrGame = isFullscreen || ProcessRuleMatcher.ShouldHide(ruleBehaviour, window.ForegroundWatcher);
		bool hasOverlayItems = OverlayStripMetrics.HasAnyItem(_settings.OverlayItems);
		Placement placement = global::Glimbar.Core.Security.PlacementResolver.Resolve(new PlacementFacts(occlusion switch
		{
			Occlusion.Fullscreen => Cover.Fullscreen,
			Occlusion.Covered => Cover.Covered,
			_ => Cover.None,
		}, ruleBehaviour, window.ForegroundWatcher.ForegroundIsGame, window.ForegroundWatcher.ExclusiveFullscreen, _settings.GamerOverlay, hasOverlayItems, _settings.GameStripEverywhere, _settings.HideInFullscreen, _reminders.IsRevealingAt(_nowSeconds()), _hiddenByUser, _settings.GameStripFullscreen, window.ForegroundWatcher.ForegroundIsFullscreen));
		bool overlayActive = placement.Overlay;
		if (_demo.Mode == "strip")
		{
			overlayActive = hasOverlayItems;
		}
		window.PanelController.SetOverlayActive(overlayActive);
		window.UpdateOverlayPlacement(overlayActive, _settings, _nowSeconds(), isFullscreen);
		window.SetBackdropSuspended(!global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.IsGlassActive(global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.ParseBackground(_settings.GameStripBackground), overlayActive, window.IsFullscreenOrGame));
		if (window.Renderer.UseSlimSurface != window.IsFullscreenOrGame)
		{
			window.Renderer.UseSlimSurface = window.IsFullscreenOrGame;
			window.NeedsRedraw = true;
		}
		window.PanelController.SetForceSlim(placement.ForceSlim);
		window.PanelController.SetCovered(placement.Covered);
		bool snapFlyoutOverhead = window.UpdateSnapFlyoutOverhead(windowDragged, _nowSeconds());
		window.SetHidden(placement.Hide);
		window.SetSnapSuppressed(snapFlyoutOverhead);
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

		int primary = Win32NativeApi.FindMonitorIndex(monitors, _settings.Monitor);
		AddIslandWindow(monitors[primary], true);
		if (_settings.AllMonitors)
		{
			for (int index = 0; index < monitors.Count; index++)
				if (index != primary) AddIslandWindow(monitors[index], false);
		}
		_islandScreenFacts.Capture(_collectScreenFacts());
	}

	private void AddIslandWindow(MonitorInfo monitor, bool primary)
	{
		IslandWindow window = new IslandWindow(_islandMetrics, monitor, primary);
		try
		{
			InitializeIslandWindow(window);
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
		window.SetExcludedFromCapture(_capture.CaptureExclusionEnabled);
	}

	private void InitializeIslandWindow(IslandWindow window)
	{
		window.Initialize(_settings);
		window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settings.IdlePet));
		window.ForegroundWatcher.ForegroundChanged += () =>
		{
			if (window.IsPrimary)
			{
				_capture.RefreshScreenshotSession(force: true);
			}
			if (_settings.DesktopWidgets.Count != 0) _desktopWidgets.RequestWidgetVisibilityCheck();
      else if (_taskbarOverlays.PrimaryOverlay != null) RedrawPrimaryIsland();
		};
		window.ForegroundWatcher.OcclusionChanged += _ =>
		{
			if (_settings.DesktopWidgets.Count != 0) _desktopWidgets.RequestWidgetVisibilityCheck();
		};
		window.HitClicked += (target, hit, x, y) => _handleIslandClick(target, hit, x, y);
		window.HitDragged += (target, hit, x, y) => _handlePointerDrag(target, hit, x, y);
		window.CompactActivityDismissed += (target, activity) =>
		{
			if (target.PanelController.DismissActivity(activity))
			{
				target.NeedsRedraw = true;
				_requestRedraw();
			}
		};
		window.MouseWheel += (target, delta) => _handleIslandMouseWheel(target, delta);
		window.NoticeSwiped += (_, direction) => _notifications.Swipe(direction);
		window.CanSwipeNotice = _notifications.CanMoveHudSelection;
		window.HorizontalMouseWheel += (target, delta) => _handleIslandWheelScroll(target, delta);
		window.ShelfItemDragStarted += (_, visibleIndex) => _shelf.StartItemDrag(visibleIndex);
		window.CaptureCardDragStarted += (sourceWindow, index) => _capture.StartCardDrag(sourceWindow.PanelController.ActiveCaptureKind, index);
		window.WidgetDragStarted += _desktopWidgets.PlaceDesktopWidget;
		window.RightClicked += target =>
		{
			if (!_capture.TrySelectCaptureCard(target) && !_controlList.HandleControlsPanelHit(target))
				_shelf.HandleItemClick(target);
		};
		window.CanLongPress = _controlList.IsControlListHit;
		window.HitLongPressed += (_, hit) => _controlList.Open(_controlList.MapIslandHitToControlListKind(hit.Kind));
		window.ControlListDragged += _controlList.SmoothScroll;

    var theme = ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
		_applyRendererPreferences(window.Renderer, _settings, theme);
		window.SetAcrylicEnabled(window.Renderer.Theme.Acrylic);
    window.Renderer.ShareSheetAvailable = _shareSheet.IsAvailable;
		window.HoverDelay = global::Glimbar.Core.Media.Lyrics.HoverDelays.FromMilliseconds(_settings.HoverDelayMs);
		_applyAccessibilitySettings(window);
		_applyPanelGeometry(window.PanelController, _settings);
		SettingsPreferencesCoordinator.ApplyPanelAvailability(window.PanelController, _settings, _demo.Mode == "agents", _demo.Mode == "proxy");
		InitializePanelState(window.PanelController);
	}

	private void InitializePanelState(CardPanelController controller)
	{
		CardPanel lastPanel = (Enum.TryParse<CardPanel>(_settings.LastPanel, out var result) ? result : CardPanel.Media);
    _settingsCoordinator.TrackActiveCardPanel(lastPanel);
		controller.LastPanel = lastPanel;
		var media = _media.Session.Snapshot;
		controller.SetMediaSessionAvailable(media.HasSession);
		controller.SetMediaPlaying(media.HasSession && media.IsPlaying);
		controller.SetFocusTimerActive(_focus.IsActive());
		controller.UpdateWidgetColumnCount(_reminders.WidgetColumnCount);
		controller.SetTickerStripVisible(global::Glimbar.Core.Widgets.Data.PriceAlert.Parse(_settings.TickerSymbols).Symbols.Length > 0);
	}

	internal void RebuildIslandLayout(bool fullRebuild = true)
	{
		if (fullRebuild)
		{
      _taskbarOverlays.TickTaskbarGuard();
			_graphicsRecovery.RequestGraphicsAdapterRecheck();
			_graphicsRecovery.ArmRepeat(_nowSeconds());
			ScreenCaptureService.ResetCaptureBackends();
      _taskbarGuard.NotifyDisplayChanged();
		}
		_desktopWidgets.Restore();
		try
		{
			_displayBrightnessController.ScanMonitors(true);
			List<MonitorInfo> list = Win32NativeApi.EnumerateMonitors();
			if (list.Count == 0)
			{
				return;
			}
			int monitorIndex = Win32NativeApi.FindMonitorIndex(list, _settings.Monitor);
			NativeRect monitorBounds = list[monitorIndex].Bounds;
			if (fullRebuild)
			{
				AppLogger.Log($"Display changed: the island's screen is {monitorBounds.Right - monitorBounds.Left}x{monitorBounds.Bottom - monitorBounds.Top} at ({monitorBounds.Left},{monitorBounds.Top}), {list.Count} screen(s)");
			}
			_islandWindows[0].Reposition(list[monitorIndex], _settings);
			_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(_islandWindows[0].Monitor));
			List<ScreenFacts> screenFacts = _collectScreenFacts();
			if (!fullRebuild || !_islandScreenFacts.IsUnchanged(screenFacts) || !PinAppsToTaskbar(list, monitorIndex))
			{
				_islandScreenFacts.Invalidate();
				foreach (IslandWindow item in _islandWindows.Skip(1))
				{
					item.Dispose();
				}
				_islandWindows.RemoveRange(1, _islandWindows.Count - 1);
				bool allWindowsAdded = true;
				if (_settings.AllMonitors)
				{
					for (int otherIndex = 0; otherIndex < list.Count; otherIndex++)
					{
						if (otherIndex != monitorIndex)
						{
							allWindowsAdded &= TryAddIslandWindow(list[otherIndex]);
						}
					}
				}
				if (!allWindowsAdded)
				{
					RecordDisplayRebuildFailure((Exception?)null);
					return;
				}
				_islandScreenFacts.Capture(screenFacts);
			}
			_displayRebuildFailures = 0;
			_displayRetryDelay = 0.0;
		}
		catch (Exception exception)
		{
			RecordDisplayRebuildFailure(exception);
		}
		finally
		{
			_desktopWidgets.ResetVisibilityCheck();
			_requestRedraw();
		}
	}

	private bool PinAppsToTaskbar(IReadOnlyList<MonitorInfo> paths, int index)
	{
		List<IslandWindow> list = _islandWindows.Skip(1).ToList();
		ILookup<string, MonitorInfo>? secondaryMonitors = (_settings.AllMonitors ? paths.Where((MonitorInfo _, int monitorIndex) => monitorIndex != index).ToLookup((MonitorInfo monitor) => Win32NativeApi.GetMonitorDeviceName(in monitor)) : null);
		if (list.Count != (secondaryMonitors?.Sum((IGrouping<string, MonitorInfo> source) => source.Count()) ?? 0))
		{
			return false;
		}
		if (secondaryMonitors == null)
		{
			return true;
		}
		if (!list.All((IslandWindow islandWindow) => secondaryMonitors[Win32NativeApi.GetMonitorDeviceName(islandWindow.Monitor)].Count() == 1))
		{
			return false;
		}
		foreach (IslandWindow item in list)
		{
			item.Reposition(secondaryMonitors[Win32NativeApi.GetMonitorDeviceName(item.Monitor)].Single(), _settings);
		}
		return true;
	}

	internal void CheckPrimaryMonitorBounds()
	{
		try
		{
			List<MonitorInfo> list = Win32NativeApi.EnumerateMonitors();
			if (list.Count != 0)
			{
        if (_taskbarOverlays.PrimaryOverlay != null)
				{
          _taskbarOverlays.TickTaskbarGuard();
				}
				NativeRect newBounds = list[Win32NativeApi.FindMonitorIndex(list, _settings.Monitor)].Bounds;
				NativeRect currentBounds = _islandWindows[0].Monitor.Bounds;
				if (newBounds.Left != currentBounds.Left || newBounds.Top != currentBounds.Top || newBounds.Right != currentBounds.Right || newBounds.Bottom != currentBounds.Bottom)
				{
					AppLogger.Log($"Screen size changed after the display change ({currentBounds.Right - currentBounds.Left}x{currentBounds.Bottom - currentBounds.Top} to {newBounds.Right - newBounds.Left}x{newBounds.Bottom - newBounds.Top}): placing the island again");
					RebuildIslandLayout(true);
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen size recheck: " + exception.Message);
		}
	}

	private void RecordDisplayRebuildFailure(Exception? exception)
	{
		_displayRebuildFailures++;
		_displayRetryDelay = ((_displayRetryDelay <= 0.0) ? 1.0 : Math.Min(30.0, _displayRetryDelay * 2.0));
		_displayRebuildAt = _nowSeconds() + _displayRetryDelay;
		_displayRebuildPending = true;
		if (_displayRebuildFailures == 1 || _displayRebuildFailures % 10 == 0)
		{
			AppLogger.Log($"Display rebuild failed ({_displayRebuildFailures} in a row), trying again in {_displayRetryDelay:0} s" + ((exception == null) ? "" : (": " + exception)));
		}
	}

	private bool TryAddIslandWindow(MonitorInfo monitor)
	{
		try
		{
			AddIslandWindow(monitor, false);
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

	internal void InvalidateIsland()
	{
		_requestRedraw();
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
