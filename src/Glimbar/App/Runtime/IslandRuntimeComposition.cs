using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Agents;
using Glimbar.Core.Integrations;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Security;
using SkiaSharp;
using Windows.Devices.Radios;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Updates;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Start;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Settings;
using Glimbar.App.Runtime;
using Glimbar.Configuration;
using Glimbar.Platform.Interop;
using Glimbar.Widgets;
using Glimbar.App.Features.Tray;

namespace Glimbar.App.Runtime;

internal sealed class IslandRuntimeComposition
{
	private WindowServiceComposition WindowServices { get; } = new();
	private readonly List<IslandWindow> _islandWindows = new List<IslandWindow>();
	private LifecycleCoordinator _lifecycle = null!;
	private FrameLoopCoordinator _frameLoop = null!;
	private SettingsCoordinator _settingsCoordinator = null!;
	private TrayCoordinator _tray = null!;
	private MediaCoordinator _media = null!;
	private TaskbarSceneCoordinator _taskbarScenes = null!;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;
	private StartCoordinator _start = null!;
	private HotkeyCoordinator _hotkeys = null!;
	private TaskbarLayoutCoordinator _taskbarLayout = null!;
	private TaskbarOverlayCoordinator _taskbarOverlays = null!;
	private DisplayCoordinator _display = null!;
	private PanelCoordinator _panelCoordinator = null!;
	private PanelClickRouter _panelClicks = null!;
	private CardWarmUpCoordinator _cardWarmUp = null!;
	private WidgetCoordinator _widgets = null!;
	private WallpaperCoordinator _wallpaper = null!;
	private ControlListCoordinator _controlList = null!;

	private AppSettings _settings => _settingsCoordinator.Current;

	private RuntimeSettingsStore _settingsStore => _settingsCoordinator.Store;

	private MediaSession _mediaSession => _media.Session;
	private SKImage? _mediaArtwork => _media.Artwork;
	private int _mediaArtworkVersion => _media.ArtworkVersion;

	internal static IslandRuntimeComposition Create()
	{
		var runtime = new IslandRuntimeComposition();
		runtime.Build();
		return runtime;
	}

	private BarInputs UpdateBarInputs(double nowSeconds, out bool changed) => _taskbarScenes.UpdateBarInputs(nowSeconds, out changed);
	private BarPins GetBarPins() => _taskbarLayout.GetBarPins();
	internal TaskbarScene BuildTaskbarScene(BarInputs inputs) => _taskbarScenes.BuildTaskbarScene(inputs);
	private List<TaskbarApp> BuildAppsForMonitor(BarInputs inputs, TaskbarOverlayController? bar) => _taskbarScenes.BuildAppsForMonitor(inputs, bar);

	private static int IndexOfTaskbarApp(TaskbarScene scene, string appKey) => TaskbarPreviewCoordinator.IndexOfTaskbarApp(scene, appKey);
	private void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty) => _taskbarPreviews.TickTaskbarPreview(nowSeconds, frameDeltaSeconds, hasOpenFlyout, ref anyWindowDirty);
	private bool IsTaskbarPreviewAnimating() => _taskbarPreviews.IsTaskbarPreviewAnimating();
	private bool TickTaskbarPreviewController() => _taskbarPreviews.TickTaskbarPreviewController();
	private void DisposeTaskbarPreview() => _taskbarPreviews.DisposeTaskbarPreview();
	private void ResetTaskbarHover(string? title = null) => _taskbarPreviews.ResetTaskbarHover(title);

	// Taskbar, tray and shutdown callers still use these members; the Start coordinators own them.
	private PinnedAppLauncher _pinnedAppLauncher => _start.PinnedAppLauncher;

	private void TrackStartLaunch(double nowSeconds) => _start.TrackStartLaunch(nowSeconds);
	private void LaunchPinnedApp(int index) => _start.LaunchPinnedApp(index);
	private void HandleGlobalHotkeyAction(string action) => _hotkeys.HandleGlobalHotkeyAction(action);

	// Other domains still use these names through the controller; the Taskbar overlay coordinator owns them.
	private TaskbarOverlayController? _primaryTaskbarOverlay => _taskbarOverlays.PrimaryOverlay;
	private List<TaskbarOverlayController> _secondaryTaskbarOverlays => _taskbarOverlays.SecondaryOverlays;
	private int _taskbarProgressMode => _taskbarOverlays.ProgressMode;
	private TaskbarShellHost? _taskbarShellHost => _taskbarOverlays.ShellHost;
	private TaskbarWorkAreaBroker _taskbarWorkAreaBroker => _taskbarOverlays.WorkAreaBroker;

	private TaskbarOverlayController? ActiveTaskbarOverlay => _taskbarOverlays.ActiveOverlay;

	private static bool IsWindowUnderCursor(nint window)
	{
		if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
			return Win32NativeApi.MonitorFromPoint(cursorPosition, 2u) == window;
		return false;
	}

	private void EnsureTaskbarShellHost(nint? targetWindow = null)
	{
		nint? foregroundWindow = targetWindow ?? ActiveTaskbarOverlay?.LastPolledForegroundWindow;
		if (!foregroundWindow.HasValue) return;
		nint window = foregroundWindow.GetValueOrDefault();
		if (window != 0 && !TaskbarActivator.IsMinimized(window))
			TaskbarActivator.ActivateWindow(window);
	}

	private bool IsCardPanelExpanded(CardPanel panel)
	{
		foreach (IslandWindow window in _islandWindows)
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private bool IsCardPanelVisible(CardPanel panel)
	{
		foreach (IslandWindow window in _islandWindows)
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel) && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private bool HasOpenControlsPanel()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsControlsPanelOpen(window))
				return true;
		return false;
	}

	private bool HasOpenVolumeControl()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsControlsPanelOpen(window) || IsMediaPanelOpen(window))
				return true;
		return false;
	}

	private bool HasOpenMediaPanel()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsMediaPanelOpen(window))
				return true;
		return false;
	}

	private static bool IsControlsPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Controls;

	private static bool IsMediaPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Media;

	private void CloseControlListIfOpen() => _controlList.CloseIfOpen();

	private void Build()
	{
		var isLowEndHardware = Environment.GetEnvironmentVariable("GLIMBAR_LOW_END") == "1" || global::Glimbar.Core.Media.Lyrics.HardwareCapabilityGate.IsAllowed(Environment.ProcessorCount, System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
		var islandMetrics = IslandMetrics.Default;
		LiquidMorphService liquidMorph = new();
		_ = StartupProfiler.RecordCheckpointAndContinue("fields begin");
		var trayIconReader = new TrayIconReader();
		var taskbarGuard = new TaskbarGuard();
		_ = StartupProfiler.RecordCheckpointAndContinue("media, tray, audio, OSD, taskbar, power");
		var displayBrightnessController = new DisplayBrightnessController();
		_ = StartupProfiler.RecordCheckpointAndContinue("brightness, bluetooth, dongles, radios");
		_ = StartupProfiler.RecordCheckpointAndContinue("notifications");
		var globalHotkeyService = new GlobalHotkeyService();
		var calendarSubscriptionService = new CalendarSubscriptionService();
		var weatherService = new WeatherService();
		var connectivityMonitor = new ConnectivityMonitor();
		var websiteWidgetService = new WebsiteWidgetService();
		var currencyRateService = new CurrencyRateService();
		AltTabRingCoordinator altTabRing = null!;
		ProxyCoordinator proxyCoordinator = null!;
		RemindersCoordinator reminders = null!;
		OnboardingCoordinator onboarding = null!;
		PhoneShareCoordinator phoneShare = null!;
		UpdateCoordinator updates = null!;
		DemoCoordinator demo = null!;
		AgentsCoordinator agents = null!;
		HudCoordinator hud = null!;
		NotificationCoordinator notifications = null!;
		FocusTimerCoordinator focus = null!;
		PanelContentCache panelContent = null!;
		PanelSnapshotCoordinator panelSnapshot = null!;
		CaptureCoordinator capture = null!;
		CardRecorderCoordinator cardRecorder = null!;
		ShelfCoordinator shelf = null!;
		ClipboardCoordinator clipboard = null!;
		DesktopWidgetCoordinator desktopWidgets = null!;
		DesktopSnowCoordinator desktopSnow = null!;
		IdleFaceCoordinator idleFace = null!;
		SystemStatsCoordinator systemStats = null!;
		PerformanceDiagnosticsCoordinator performance = null!;
		MemoryCoordinator memory = null!;
		GraphicsRecoveryCoordinator graphicsRecovery = null!;
		DeviceConnectivityCoordinator connectivity = null!;
		PowerCoordinator power = null!;
		AudioCoordinator audio = null!;
		QuickSettingsCoordinator quickSettings = null!;
		TaskbarMenuCoordinator taskbarMenu = null!;
		TaskbarTooltipCoordinator taskbarTooltips = null!;
		TaskbarFlyoutCoordinator taskbarFlyouts = null!;
		ExpectedWindowCoordinator expectedWindows = null!;
		TaskbarInputCoordinator taskbarInput = null!;
		BackgroundServicesCoordinator backgroundServices = null!;
		LiveActivityCoordinator activity = null!;
		SettingsPreferencesCoordinator settingsPreferences = null!;
		_ = StartupProfiler.RecordCheckpointAndContinue("shelf, clipboard, hotkeys, calendar, weather, ping, sites, rates");
		var screenTimeTracker = new ScreenTimeTracker(Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "screen-time.json"));
		_ = StartupProfiler.RecordCheckpointAndContinue("screen time, lyrics, stats, fps, mic, sound check");
		var privacyConsentMonitor = new PrivacyConsentMonitor();
		var shareSheetService = new ShareSheetService();
		var uptimeStopwatch = Stopwatch.StartNew();
		_ = StartupProfiler.RecordCheckpointAndContinue("downloads, privacy, camera, share, call, timer and the rest to here");
		_ = StartupProfiler.RecordCheckpointAndContinue("notices and widgets");
		_ = StartupProfiler.RecordCheckpointAndContinue("music app, thumbnails and the rest to here");
		_settingsCoordinator = new SettingsCoordinator(
			RuntimeSettingsStore.LoadStartupSettings(),
			_islandWindows,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => notifications!.Show(title, body, onClick, seconds, glyph),
			WindowServices.Settings,
			WindowServices.Dialogs,
			privacyConsentMonitor,
			tile => _widgets!.RenderWidgetTileAsync(tile),
			() => PostToMainThread(desktopWidgets!.ClearDesktopWidgets),
			() => PostToMainThread(() => desktopWidgets!.Arrange(null)),
			action => PostToMainThread(() =>
			{
				// The settings window has just minimized. Use the same actions as the island's capture library.
				if (action == IslandActionCatalog.Screenshot) capture!.BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Screenshot);
				else if (action == IslandActionCatalog.ScreenRecord) capture!.BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Recording);
			}),
			() => RequestShutdown("installing an update"),
			() => PostToMainThread(() => clipboard!.ClearAll()),
			() => PostToMainThread(onboarding!.StartTour),
			() => globalHotkeyService.RegistrationResults,
			() => _media!.Session.GetSeenAppIds(),
			() => audio!.HasVolumeFlyout,
			(settings, reminder) => reminders!.AddToSettings(settings, reminder),
			(settings, onSave, initialText, onClosed) => reminders!.ShowReminderEditor(settings, onSave, initialText, onClosed));
		taskbarInput = new TaskbarInputCoordinator(
			() => _settings,
			() => _taskbarOverlays!,
			() => _taskbarScenes!,
			() => _taskbarLayout!,
			() => taskbarFlyouts!,
			() => _start!,
			() => quickSettings!,
			PostToMainThread,
			() => IslandWindow.Overlay.Handle,
			() => EnsureTaskbarShellHost(),
			() => _mediaSession.TogglePlayPause(),
			() => focus!.Toggle(),
			app => _taskbarPreviews!.HandleTaskbarAppHover(app),
			app => taskbarMenu!.TryActivateHiddenTaskbarApp(app),
			key => taskbarMenu!.GetTaskbarWindowsForApp(key),
			(scene, slot, clickPoint) => taskbarMenu!.HandleTaskbarSlotContextMenu(scene, slot, clickPoint),
			(items, onSelected, anchorPoint) => taskbarMenu!.ShowTaskbarPopupMenu(items, onSelected, anchorPoint),
			(app, launch) => taskbarMenu!.PinOrUnpinTaskbarApp(app, launch),
			(appKey, monitor) => expectedWindows!.Track(appKey, monitor));
		_taskbarOverlays = new TaskbarOverlayCoordinator(
			_settingsStore,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			InvalidateIsland,
			PostToMainThread,
			() => _islandWindows,
			() => IslandWindow,
			() => WindowServices.StartMenu.IsOpen,
			() => _loopCursor,
			() => _loopCursorValid,
			() => _loopForegroundWindow,
			GetLoopForeignForegroundWindow,
			() => taskbarMenu!.IsOpen,
			() => _taskbarPreviews.Controller,
			() => taskbarFlyouts!.HasOpenIconFlyout(),
			IsOnBatteryPower,
			() => performance!.GetMotionFrameStepIntervalSeconds(),
			settings => cardRecorder!.ResolveEffectiveSurface(settings),
			ShouldUseCustomTaskbar,
			UsesIslandTaskbarStyle,
			() => IslandSide,
			GetSideReservedHeight,
			ShouldCaptureTaskbarGlass,
			(rect, point) => rect.ContainsPoint(point.X, point.Y),
			(bar, foregroundWindow) => taskbarFlyouts!.CheckTaskbarBarForeground(bar, foregroundWindow),
			(now, foregroundWindow) => taskbarFlyouts!.UpdateFlyout(now, foregroundWindow),
			() => _tray!.ReleaseAllTrayHover(),
			(bar, open) => _tray!.RelayTrayHover(bar, open),
			bar => _tray!.IsTrayPopupShown(bar),
			DisposeTaskbarPreview,
			() => taskbarFlyouts!.RestoreNotificationCenterPosition(),
			() => _tray!.ApplyTaskbarAutoHide(),
			taskbarInput.LaunchTaskbarAppByName,
			taskbarInput.HandleTaskbarClick,
			taskbarInput.ActivateTaskbarSlot,
			taskbarInput.IsTaskbarAppRunning,
			BindTaskbarOrdering,
			taskbarInput.ReorderTaskbarPins,
			taskbarInput.UnpinTaskbarSlot,
			taskbarInput.PinDroppedTaskbarApps,
			(bar, press, delta) => quickSettings!.HandleQuickVolumeWheel(bar, press, delta),
			taskbarInput.SyncTaskbarNumberKeys,
			() => _taskbarLayout!.BeginWatchingPins(),
			taskbarInput.DisableTaskbarNumberKeyboardHook,
			() => _taskbarLayout!.StopWatchingPins(),
			now => _taskbarLayout!.RefreshTaskbarPins(now),
			now => expectedWindows!.Reconcile(now),
			TrackStartLaunch,
			() => taskbarFlyouts!.RefreshOpenIconFlyout(),
			BuildTaskbarScene,
			BuildAppsForMonitor,
			UpdateBarInputs,
			(bar, slot, scene) => taskbarTooltips!.GetTaskbarSlotTooltip(bar, slot, scene),
			TickTaskbarPreviewController,
			TickTaskbarPreview,
			IsTaskbarPreviewAnimating,
			() => _taskbarPreviews.Controller?.ReapplyCaptureExclusion(),
			HasTaskbarPointerInteraction,
			() => _taskbarScenes!);
		hud = new HudCoordinator(
			() => _settings,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			InvalidateIsland,
			() => _redraw.Request(),
			PostToMainThread);
		focus = new FocusTimerCoordinator(
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			ForEachCardPanel,
			tile => _widgets!.InvalidateWidgetTileCache(tile),
			InvalidateIsland,
			hud.Show,
			_settingsCoordinator.QueueSettingsEdit,
			islandMetrics.BatteryHudSeconds);
		notifications = new NotificationCoordinator(
			() => _settings,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			islandMetrics.HudSeconds,
			islandMetrics.NotificationSeconds,
			() => _islandWindows,
			hud,
			InvalidateIsland,
			path => shelf!.AddIncomingFile(path),
			() => capture!.OpenRecordingLauncher(IslandWindow),
			CaptureCoordinator.GetCaptureGlassWarning,
			PostToMainThread);
		connectivity = new DeviceConnectivityCoordinator(
			_settingsStore,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => notifications.Show(title, body, null, 0f, glyph),
			hud.Show,
			OpenPath,
			islandMetrics.BatteryHudSeconds);
		power = new PowerCoordinator(
			_settingsStore,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => notifications.Show(title, body, null, 0f, glyph),
			(notification, onClick) => notifications.Enqueue(notification, onClick),
			(notification, onClick) => notifications.EnqueueHudNotice(notification, onClick),
			hud.Show,
			row => WindowServices.Settings.SelectPowerPlanRow(row),
			islandMetrics.HudSeconds,
			islandMetrics.BatteryHudSeconds);
		audio = new AudioCoordinator(
			_settingsStore,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			() => _redraw.Request(),
			hud.Show,
			notifications.Show,
			(notification, onClick) => notifications.Enqueue(notification, onClick),
			(notification, onClick) => notifications.EnqueueHudNotice(notification, onClick),
			OpenPath,
			IsCardPanelVisible,
			IsCardPanelExpanded,
			() => privacyConsentMonitor.Snapshot,
			() => demo.Mode,
			HasOpenVolumeControl,
			CloseControlListIfOpen,
			() => activity.HandleMicMuteChanged(),
			islandMetrics.HudSeconds);
		quickSettings = new QuickSettingsCoordinator(
			_settingsStore,
			connectivity,
			power,
			audio,
			InvalidateIsland,
			hud.Show,
			(notification, onClick) => notifications.Enqueue(notification, onClick),
			(notification, onClick) => notifications.EnqueueHudNotice(notification, onClick),
			PostToMainThread,
			() => systemStats!.IsOverlayStripVisible(),
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost,
			bar => _taskbarScenes!.GetScene(bar),
			(bar, bounds) => taskbarFlyouts!.BeginQuickSettingsPlacement(bar, bounds),
			(bar, bounds) => taskbarFlyouts!.BeginNotificationCenterPlacement(bar, bounds),
			(items, onSelected, anchorPoint) => taskbarMenu!.ShowTaskbarPopupMenu(items, onSelected, anchorPoint),
			() => ActiveTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			EnsureTaskbarShellHost,
			GetLoopForeignForegroundWindow,
			() => _primaryTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			() => IslandWindow.ForegroundWatcher.ForegroundProcessName,
			islandMetrics.HudSeconds);
		_taskbarOverlays.Cards = quickSettings.Cards = new TrayCardCoordinator(_taskbarOverlays, audio, connectivity,
 displayBrightnessController, calendarSubscriptionService, notifications, PostToMainThread, () => ActiveTaskbarOverlay?.ReduceMotion == true, () => _settings.NotificationsPanel);
		_controlList = new ControlListCoordinator(
			connectivity,
			power,
			quickSettings,
			IsCardPanelVisible,
			InvalidateIsland,
			OpenPath,
			audio.CloseDevicePicker,
			() => uptimeStopwatch.Elapsed.TotalSeconds);
		_taskbarScenes = new TaskbarSceneCoordinator(
			() => _settings,
			() => _taskbarShellHost,
			() => _primaryTaskbarOverlay,
			_secondaryTaskbarOverlays,
			() => _taskbarProgressMode,
			ResolvePinCommands,
			() => _loopForegroundWindow,
			() => _mediaSession.Snapshot,
			() => _mediaArtworkVersion,
			() => _mediaArtwork,
			now => focus.GetBarTimerText(now),
			now => quickSettings.IsFocusAssistEnabled(now),
			now => quickSettings.GetKeyboardSnapshot(now),
			() => audio.VolumeSnapshot,
			() => power.Snapshot,
			() => _taskbarOverlays.NetworkStatusMonitor?.Snapshot ?? default,
			() => _taskbarLayout!.GetBarPins(),
			GetStartMenuLaunchMap,
			ArrangeTrayIcons);
		connectivity.AttachListContext(() => _controlList.Kind);
		_taskbarLayout = new TaskbarLayoutCoordinator(
			_settingsStore,
			() => _islandWindows,
			() => cardRecorder!.Active,
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			bar => _taskbarScenes.GetScene(bar),
			WindowServices.Popups,
			() => taskbarFlyouts.OpenIconFlyout is { Kind: IconFlyoutKind.TrayIcons } flyout ? flyout.Bar : null,
			InvalidateIsland);
		taskbarMenu = new TaskbarMenuCoordinator(
			_settingsStore,
			WindowServices.TrayMenu,
			_taskbarOverlays,
			_taskbarLayout,
			(appKey, monitor) => expectedWindows!.Track(appKey, monitor),
			title => ResetTaskbarHover(title),
			_settingsCoordinator.QueueSettingsEdit,
			_settingsCoordinator.OpenSettingsSection,
			PostToMainThread);
		_media = new MediaCoordinator(
			() => _settings,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandWindows,
			liquidMorph,
			() => _redraw.Request(),
			InvalidateIsland,
			_settingsCoordinator.QueueSettingsEdit,
			(snapshot, now) => idleFace!.UpdateMediaState(snapshot, now),
			() =>
			{
				if (_taskbarScenes.PrimaryScene is { } scene) scene.Extras.Artwork = null;
				foreach (var secondary in _taskbarScenes.ScenesByOverlay.Values) secondary.Extras.Artwork = null;
			},
			HasOpenMediaPanel,
			() => focus.IsActive(),
			() => audio.VolumeSnapshot,
			() => audio.QueueMuteToggle(),
			ScheduleSettledRedraw,
			() => notifications.GetHoveredNotice() is not null,
			enabled => globalHotkeyService.SetDeleteHotkeyEnabled(enabled));
		_widgets = new WidgetCoordinator(
			_settingsStore,
			() => _islandWindows,
			PostToMainThread,
			() => _redraw.Request(),
			InvalidateIsland,
			_settingsCoordinator.OpenSettingsSection,
			focus.Toggle,
			focus.Timer,
			active => ForEachCardPanel(panel => panel.SetFocusTimerActive(active)),
			WindowServices.Widgets,
			WindowServices.TodoEditor,
			WindowServices.TextEditor,
			WindowServices.Calculator,
			currencyRateService,
			websiteWidgetService,
			connectivityMonitor,
			screenTimeTracker,
			connectivity,
			nowSeconds => panelSnapshot!.Build(nowSeconds),
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _mediaSession.Snapshot.IsPlaying,
			visible => backgroundServices.SetPriceTickerPanelVisible(visible));
		desktopWidgets = new DesktopWidgetCoordinator(
			_settingsStore,
			() => _islandWindows,
			PostToMainThread,
			InvalidateIsland,
			() => _display!.RedrawPrimaryIsland(),
			_settingsCoordinator.OpenSettingsSection,
			hit => HandleIslandClick(IslandWindow, hit, 0f, 0f),
			widgetName => _widgets.ShowDesktopWidgetLabelEditor(widgetName),
			window => _widgets.GetWidgetTileScale(window),
			widgetName => _widgets.GetWidgetPixelScale(widgetName),
			widgetName => _widgets.InvalidateWidgetName(widgetName),
			tile => _widgets.QueueTileInvalidation(tile),
			onInvalidated => _widgets.DrainInvalidations(onInvalidated),
			() => _mediaSession.Snapshot,
			() => _mediaArtwork,
			focus.Timer,
			() => _display!.ChromaOnDesktopWidgets,
			nowSeconds => panelSnapshot!.Build(nowSeconds),
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			GetScrollAwareFrameIntervalSeconds,
			settings => cardRecorder!.ResolveEffectiveSurface(settings),
			weatherService,
			WindowServices.Widgets,
			TraceRenderLoop);
		desktopSnow = new DesktopSnowCoordinator(
			_settingsStore,
			() => _islandWindows,
			WindowServices.Widgets,
			action =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays()) action(overlay);
			},
			tile => desktopWidgets.GetDesktopWidgetSizeScale(tile),
			widgetName => _widgets.GetWidgetPixelScale(widgetName));
		idleFace = new IdleFaceCoordinator(
			_settingsStore,
			() => _islandWindows,
			privacyConsentMonitor,
			weatherService,
			power,
			() => systemStats!.Current,
			calendarSubscriptionService);
		StartupProfiler.RecordCheckpoint("App's fields made");
		altTabRing = new AltTabRingCoordinator(
			() => _settings,
			() => _islandWindows,
			() => _display!.ProcessRuleSet,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			InvalidateIsland);
		memory = new MemoryCoordinator(
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			IsCardWarmUpActive,
			() => _wallpaper!.LastAction,
			() => _islandWindows.Count,
			() => GetTaskbarOverlays().Count,
			() => _settings.DesktopWidgets.Count,
			InvalidateIsland,
			TraceRenderLoop);
		systemStats = new SystemStatsCoordinator(
			() => _settings,
			() => _islandWindows,
			tile => desktopWidgets.IsVisible(tile),
			_widgets.GetEnabledWidgetTiles,
			() => idleFace.Kind,
			window => idleFace.ShouldShow(window),
			() => _mediaSession.Snapshot.IsPlaying);
		graphicsRecovery = new GraphicsRecoveryCoordinator(
			() => _islandWindows,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _wallpaper!.IsPlaying,
			memory.TrimMemoryAndLog,
			memory.LogMemoryFootprint,
			RequestShutdown,
			() =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays())
					overlay.CheckForAdapterChange();
			},
			() => altTabRing.CheckForAdapterChange());
		performance = new PerformanceDiagnosticsCoordinator(
			() => _settings,
			() => _islandWindows,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			IsOnBatteryPower,
			() => cardRecorder!.Active,
			() => _wallpaper!.PlayingFrameRate,
			() => _wallpaper!.LastAction,
			window => _primaryTaskbarOverlay is not null &&
				taskbarFlyouts!.IsFlyoutOnMonitor(window.Monitor.Bounds),
			_taskbarOverlays.ResetTaskbarOverlays,
			(captureGlass, snapshotSettled, cardShowing, atRest, now) =>
				capture!.SyncCapturePolicy(captureGlass, snapshotSettled, cardShowing, atRest, now),
			(on, fps) => phoneShare!.SetGlassEffect(on, fps),
			isLowEndHardware,
			() => _settings.DesktopWidgets.Count(widget => desktopWidgets.IsOnScreen(widget.Tile)),
			() => _primaryTaskbarOverlay is { } bar && !bar.IsHidden(),
			() => IslandWindow.PanelController.Mode,
			message => memory.LogMemoryGrowth(message),
			edit => _settingsCoordinator.Store.QueueEdit(edit),
			() =>
			{
				IslandWindow.CompositionRenderer.SimulateDeviceLoss();
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SimulateDeviceLoss();
			},
			() =>
			{
				IslandWindow window = IslandWindow;
				double now = uptimeStopwatch.Elapsed.TotalSeconds;
				return new LoopReportSample(
					Mode: window.PanelController.Mode.ToString(),
					Panel: window.PanelController.CurrentPanel.ToString(),
					OverlayActive: window.PanelController.OverlayActive,
					PanelAnimating: window.PanelController.IsAnimating,
					RendererNeedsRedraw: window.Renderer.NeedsRedraw,
					RendererNeedsAnimationFrame: window.Renderer.NeedsAnimationFrame,
					AnimationRequester: window.Renderer.AnimationRequester,
					StatsNeeded: systemStats.NeedsSystemStats(),
					DownloadsPolling: activity.NeedsDownloadPolling(),
					ActiveDuration: audio.IsCallSessionActive,
					FocusTimerRunning: focus.IsRunning(),
					IslandHidden: window.IsHidden,
					QuietSeconds: memory.QuietSeconds(now));
			},
			(island, bar, ring) =>
			{
				IslandWindow window = IslandWindow;
				return new LoopSlowPassSample(
					IslandFrameTimings: island ? window.CompositionRenderer.DescribeFrameTimings() : "no frame",
					TaskbarFrameTimings: bar ? _primaryTaskbarOverlay?.FrameTimings ?? "" : "no frame",
					AltTabFrameTimings: ring ? altTabRing.FrameTimings : "no frame",
					Panel: window.PanelController.CurrentPanel.ToString(),
					Mode: window.PanelController.Mode.ToString());
			});
		_taskbarPreviews = new TaskbarPreviewCoordinator(
			() => _settings,
			() => _primaryTaskbarOverlay,
			_secondaryTaskbarOverlays,
			() => ActiveTaskbarOverlay,
			bar => _taskbarScenes.GetScene(bar),
			() => IslandWindow.PanelController.ReduceMotion,
			() => IslandWindow.Overlay.Handle,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => altTabRing.IsSelecting,
			HasTaskbarDraggingPin,
			() => taskbarMenu!.IsOpen,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			PostToMainThread,
			InvalidateIsland,
			hud.RunAfterDelay,
			windowHandle => _taskbarShellHost?.CloseTaskWindow(windowHandle),
			taskbarInput.ActivateTaskbarApp,
			() => EnsureTaskbarShellHost(),
			() => _mediaSession.Snapshot,
			() => _mediaSession.SkipPrevious(),
			() => _mediaSession.TogglePlayPause(),
			() => _mediaSession.SkipNext(),
			ShouldCaptureTaskbarGlass,
			() => performance.GetMotionFrameStepIntervalSeconds(),
			IsOnBatteryPower);
		taskbarTooltips = new TaskbarTooltipCoordinator(
			() => _settings,
			() => _mediaSession.Snapshot,
			() => power.Snapshot.SecondsRemaining,
			() => quickSettings.KeyboardLayoutName,
			() => _taskbarPreviews.Controller,
			() => _taskbarPreviews.ActiveTarget);
		proxyCoordinator = new ProxyCoordinator(
			() => new ProxySurfaceState(
				IsCardPanelVisible(CardPanel.Proxy),
				_widgets.IsWidgetPanelVisibleFor(WidgetTiles.Proxy),
				desktopWidgets.IsVisible(WidgetTiles.Proxy)),
			PostToMainThread,
			InvalidateIsland,
			widgetName => desktopWidgets.InvalidateWidget(widgetName),
			() => desktopWidgets.QueueTileRefresh(WidgetTiles.Proxy),
			_settingsCoordinator.OpenSettingsSection,
			() => _redraw.Request());
		desktopWidgets.AttachProxy(proxyCoordinator);
		reminders = new RemindersCoordinator(
			() => _settings,
			_widgets.GetEnabledWidgetTiles,
			columnCount => ForEachCardPanel(panel => panel.UpdateWidgetColumnCount(columnCount)),
			_settingsCoordinator.QueueSettingsEdit,
			PostToMainThread,
			(title, message, glyph) => notifications.Show(title, message, null, 0f, glyph),
			notification => notifications.Enqueue(notification),
			(seconds, title) => hud.Show(HudKind.Reminder, seconds, title),
			nowSeconds => hud.CanShowReminder(nowSeconds),
			hud.ClearReminder,
			subtitle => _islandWindows.ForEach(window => window.Renderer.ReminderSubtitle = subtitle),
			() => _redraw.Request(),
			InvalidateIsland,
			() => _display!.HiddenByUser = false,
			() => ForEachCardPanel(panel => panel.SetForceSlim(false)),
			() => _islandWindows.Exists(window => window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel),
			WindowServices.ReminderDialog.ShowReminderEditor);
		updates = new UpdateCoordinator(
			() => _settings,
			() => _lifecycle!.ShutdownReason,
			() => demo.Mode is not null,
			PostToMainThread,
			(title, body, action) => notifications.Show(title, body, action, 8f, NoticeGlyph.Download),
			_settingsCoordinator.OpenSettingsSection);
		onboarding = new OnboardingCoordinator(
			() => _settings,
			() => OpenSettingsOnStartup,
			() => demo.Mode,
			() =>
			{
				_settingsStore.Replace(_settings with { HasSeenWelcome = true });
			},
			action => hud.RunAfterDelay(1500, action),
			PostToMainThread,
			_settingsCoordinator.CreateSettingsContext,
			_settingsCoordinator.QueueSettingsEdit,
			() =>
			{
				foreach (IslandWindow window in _islandWindows)
					window.SetHidden(true);
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(true);
				hud.Hide();
			},
			() =>
			{
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(false);
				InvalidateIsland();
			},
			() => _taskbarScenes.PrimaryScene, WindowServices.WelcomeTour, WindowServices.Settings);
		cardRecorder = new CardRecorderCoordinator(
			() => _settings,
			() => _islandWindows,
			InvalidateIsland,
			settings => settingsPreferences!.ApplyThemeToSurfaces(settings),
			_taskbarOverlays.ResetTaskbarOverlays,
			PostToMainThread,
			_settingsStore.QueueEdit,
			_settingsCoordinator.OpenSettingsSection,
			(settings, onContinueWithoutCapture, onCaptureReady) => WindowServices.Dialogs.ShowBorderlessCapturePrompt(settings, onContinueWithoutCapture, onCaptureReady));
		clipboard = new ClipboardCoordinator(
			() => _settings,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandWindows,
			islandMetrics.HudSeconds,
			InvalidateIsland,
			() => phoneShare!.RefreshClipboard(),
			PostToMainThread,
			hud.Show,
			notifications.Show,
			_settingsStore.QueueEdit,
			snippets => WindowServices.Settings.RefreshClipboardSnippets(snippets));
		shelf = new ShelfCoordinator(
			() => _settings,
			() => _islandWindows,
			() => IslandWindow,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			PostToMainThread,
			notifications.Show,
			(window, fromPhone, nowSeconds) => phoneShare!.Open(window, fromPhone, nowSeconds),
			paths => shareSheetService.ShowShareSheet(paths));
		capture = new CaptureCoordinator(
			() => _settings,
			() => _islandWindows,
			() => IslandWindow,
			HasVisibleFullscreenIsland,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			islandMetrics.HudSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			_taskbarOverlays.ResetTaskbarOverlays,
			() => performance!.UpdatePerformanceBudget(),
			PostToMainThread,
			notifications.Show,
			OpenPath,
			path => shelf.AddIncomingFile(path));
		phoneShare = new PhoneShareCoordinator(
			() => _settings,
			() => demo.Mode,
			() => shelf.ItemsSnapshot,
			() => clipboard.HistoryEntries,
			() => clipboard.CurrentEntryKey,
			islandMetrics.ExpandedWidth,
			liquidMorph,
			OpenPath,
			PostToMainThread,
			InvalidateIsland,
			settings => settingsPreferences!.ReplaceSettings(settings),
			(title, message, glyph) => notifications.Show(title, message, null, 0f, glyph),
			drawer =>
			{
				settingsPreferences!.ApplyPhoneDrawerTheme(drawer, _settingsCoordinator.Current);
				(bool On, double Fps) glass = performance.GlassCaptureState;
				drawer.SetGlassEffect(glass.On, glass.Fps);
			},
			path => shelf.EnqueuePhoneFile(path),
			text => clipboard.EnqueueIncomingText(text));
		demo = new DemoCoordinator(
			() => _settings,
			settings => _settingsCoordinator.Store.Set(settings),
			(settings, previous) => settingsPreferences!.ApplySettings(settings, previous),
			() => reminders.ApplyLayout(),
			_settingsCoordinator.OpenSettingsWindow,
			target => WindowServices.Settings.PendingSettingsTarget = target,
			() => onboarding.StartTour(),
			text => reminders.ShowNewReminderInput(text),
			reminder => reminders.AddReminder(reminder),
			on => WindowServices.Widgets.UseWpfTopmostForWidgets = on,
			desktopWidgets.Restore,
			ForEachCardPanel,
			focus.Toggle,
			InvalidateIsland,
			index => _panelCoordinator!.SelectedHudNoticeIndex = index,
			seconds => phoneShare.Open(IslandWindow, false, seconds),
			() => phoneShare.ShowCloseConfirm(),
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			paths => shelf.AddPathsBeingAdded(paths),
			paths => shelf.RemovePathsBeingAdded(paths),
			paths => shelf.AddPaths(paths),
			items => clipboard.SeedTexts(items),
			(path, width, height) => clipboard.SeedImage(path, width, height),
			paths => clipboard.SeedFiles(paths),
			filter => clipboard.SetFilter(filter),
			backgroundServices.UpsertTiles,
			item => notifications.Enqueue(item),
			(item, onClick) => notifications.EnqueueHudNotice(item, onClick),
			device => connectivity.SetConnectedBluetoothDevice(device),
			hud.Show,
			hud.RunAfterDelay,
			PostToMainThread);
		agents = new AgentsCoordinator(
			() => _settings,
			() => demo.Mode == "agents",
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => islandMetrics.NotificationSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => notifications.Show(title, body, onClick, seconds, glyph),
			WindowServices.TextEditor.ShowTextInputDialog);
		_wallpaper = new WallpaperCoordinator(
			() => _settings,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			() => _hasRenderedIsland,
			() => _primaryTaskbarOverlay is { } taskbar && !taskbar.IsHidden() && !_taskbarOverlays.HasRenderedPrimaryTaskbar,
			() => IsCardWarmUpStarted,
			memory.TrimWorkingSet,
			InvalidateIsland,
			text => WindowServices.Settings.WallpaperStatusText = text,
			TraceRenderLoop);
		_start = new StartCoordinator(
			() => _settings,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays.Count,
			taskbarInput.GetTaskbarWindowHandle,
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>(),
			() => _taskbarProgressMode != 0,
			() => taskbarInput.NumberKeyWindowHooked,
			IsWindowUnderCursor,
			TaskbarInputCoordinator.IsTaskbarInputTimely,
			(settings, anchor, actions, timing) => WindowServices.StartMenu.Toggle(settings, anchor, actions, timing),
			(settings, target, fallback) => WindowServices.Dialogs.ConfirmStoreAppUninstall(settings, target, fallback),
			MutateTaskbarPins,
			_settingsCoordinator.QueueSettingsEdit,
			() => _islandWindows,
			(title, body, onClick, seconds, glyph) => notifications.Show(title, body, onClick, seconds, glyph),
			(settings, prompt, onSelected) => WindowServices.ApplicationPicker.ShowAppSlotPicker(settings, prompt, onSelected));
		_hotkeys = new HotkeyCoordinator(
			_start.LaunchPinnedApp,
			() => _display!.HiddenByUser,
			hidden => _display!.HiddenByUser = hidden,
			() => IslandWindow,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _mediaSession.TogglePlayPause(),
			focus.Toggle,
			audio.RequestMuteToggle,
			audio.SwitchDefaultAudioOutput,
			power.ShowPowerModeNotice,
			clipboard.PickScreenColour,
			capture.TakeScreenshot,
			capture.ToggleScreenRecording,
			reminders.ShowNewReminderInput,
			() =>
			{
				if (notifications.GetHoveredNotice() is { } hovered)
					notifications.RemoveNotice(hovered);
			},
			InvalidateIsland);

		_display = new DisplayCoordinator(
			_settingsStore,
			_islandWindows,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			islandMetrics,
			_settingsCoordinator.TrackActiveCardPanel,
			() => _primaryTaskbarOverlay != null,
			action =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays()) action(overlay);
			},
			_taskbarOverlays.TickTaskbarGuard,
			taskbarGuard.NotifyDisplayChanged,
			displayBrightnessController,
			graphicsRecovery,
			desktopWidgets,
			systemStats,
			power,
			notifications,
			hud,
			capture,
			shelf,
			_controlList,
			reminders,
			focus,
			demo,
			_media,
			() => shareSheetService.IsAvailable,
			() => _redraw.Request(),
			HandleIslandClick,
			HandlePointerDrag,
			HandleIslandMouseWheel,
			HandleIslandWheelScroll,
			settings => cardRecorder.ResolveEffectiveSurface(settings),
			SettingsPreferencesCoordinator.ApplyRendererPreferences,
			SettingsPreferencesCoordinator.ApplyPanelGeometry,
			ApplyAccessibilitySettings,
			TaskbarOverlayCoordinator.CollectScreenFacts);
		panelContent = new PanelContentCache(
			calendarSubscriptionService,
			_start.PinnedAppLauncher,
			capture,
			shelf,
			AudioCoordinator.CreateDemoCalendarEvents);
		_panelCoordinator = new PanelCoordinator(
			() => _settings,
			_islandWindows,
			shelf,
			clipboard,
			audio,
			displayBrightnessController,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			_ => _media.NoteMusicVolumeActivity(),
			notifications,
			quickSettings.SetNightLightStrength,
			backgroundServices.SetBrightnessDragWindow,
			() => hud.IsShowing(HudKind.Notification),
			proxyCoordinator.HandleWheel,
			proxyCoordinator.ResetNodeList,
			proxyCoordinator.ScrollNodes,
			_controlList.ScrollBy,
			capture.AccumulateWheel,
			agents.ScrollPanel,
			() => backgroundServices.HasTiles,
			enabled => ForEachCardPanel(cardPanel => cardPanel.SetTilesEnabled(enabled)),
			panel => IslandWindow.PanelController.SelectPanel(panel),
			() => demo.Mode,
			() => audio.SetCallPreview(true),
			seconds => IslandWindow.SetOpenWithGracePeriod(true, seconds, "the demo"));
		var controlClicks = new PanelControlClickHandler(
			_controlList,
			quickSettings,
			power,
			audio,
			connectivity);
		_panelClicks = new PanelClickRouter(
			_panelCoordinator,
			() => uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			proxyCoordinator.ResetNodeList,
			proxyCoordinator.ScrollNodes,
			proxyCoordinator.HandleClick,
			_settingsCoordinator.OpenSettingsSection,
			_media.HandleClick,
			shelf.HandleClick,
			clipboard.HandleClick,
			notifications.ActivateHudNotice,
			notifications.HandleClick,
			notifications.Clear,
			HandleTimerClick,
			HandleWidgetClick,
			hit => reminders.HandleClick(hit),
			agents.HandlePanelHit,
			_start.SetPinnedAppSlot,
			capture.HandlePanelClick,
			controlClicks.HandleControlClick,
			(window, hit) => audio.HandleCallClick(window, hit,
				index => index >= 0 && index < panelSnapshot!.CalendarEvents.Count ? panelSnapshot.CalendarEvents[index].Link : null),
			capture.HandleShortcut);
		_cardWarmUp = new CardWarmUpCoordinator(
			() => _settings,
			isLowEndHardware,
			IsWallpaperRevealBlocked,
			() => hud.VisibleUntil,
			_islandWindows,
			memory.CollectGarbageNow,
			memory.TrimWorkingSet,
			_widgets.GetEnabledWidgetTiles,
			islandMetrics,
			nowSeconds => panelSnapshot!.Build(nowSeconds),
			() => new HudContent(hud.Kind, audio.VolumeSnapshot, power.Snapshot,
				displayBrightnessController.Snapshot, connectivity.ConnectedBluetoothDevice, notifications.CurrentHudNotification, hud.Message, clipboard.ScreenColour),
			() => _mediaSession.Snapshot,
			() => _mediaArtwork,
			_ => _widgets.LoadPhotoIfDue(),
			TraceRenderLoop);
		_tray = new TrayCoordinator(
			_settingsStore,
			WindowServices.TrayMenu,
			_pinnedAppLauncher,
			focus,
			reminders,
			notifications,
			_settingsCoordinator.OpenSettingsWindow,
			RequestShutdown,
			LaunchPinnedApp,
			() => _redraw.Request(),
			taskbarMenu.SetTaskbarMenuOpen,
			PostToMainThread,
			() =>
			{
				_display.HiddenByUser = false;
				phoneShare.Open(IslandWindow, false, uptimeStopwatch.Elapsed.TotalSeconds);
			},
			() => _taskbarShellHost,
			bar => _taskbarScenes.GetScene(bar),
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			_taskbarWorkAreaBroker,
			taskbarGuard,
			trayIconReader,
			() => _islandWindows.Any(islandWindow => islandWindow.HasSideAnchor),
			HasForegroundFullscreenContent);
		taskbarFlyouts = new TaskbarFlyoutCoordinator(
			_settingsStore,
			WindowServices.Popups,
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost,
			bar => _taskbarScenes.GetScene(bar),
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			taskbarInput.GetTaskbarWindowHandle,
			IndexOfTaskbarApp,
			TaskbarTooltipCoordinator.GetTaskbarAppDisplayName,
			taskbarMenu.ShowTaskbarAppMenu,
			taskbarMenu.TryActivateHiddenTaskbarApp,
			(app, foregroundWindow, shellHostWindow, actionLabel) => taskbarInput.ExecuteTaskbarAppAction(app, foregroundWindow, shellHostWindow, actionLabel),
			() => ResetTaskbarHover((string?)null),
			UpdateFlyoutTrayDrag,
			_tray.RelayFlyoutTrayHover,
			_tray.ResetFlyoutTrayHover,
			PostToMainThread,
			_taskbarWorkAreaBroker);
		expectedWindows = new ExpectedWindowCoordinator(
			() => _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>(),
			() => _secondaryTaskbarOverlays.Count,
			taskbarMenu.ResolveWindowProcessName,
			() => uptimeStopwatch.Elapsed.TotalSeconds);
		backgroundServices = new BackgroundServicesCoordinator(
			() => _settings,
			() => _islandWindows,
			uptimeStopwatch,
			audio,
			cardRecorder,
			performance,
			_wallpaper,
			quickSettings,
			_controlList,
			clipboard,
			phoneShare,
			shelf,
			capture,
			proxyCoordinator,
			_media,
			agents,
			notifications,
			reminders,
			_start.PinnedAppLauncher,
			hud,
			displayBrightnessController,
			calendarSubscriptionService,
			_display.ForEachCardPanel,
			IsCardPanelExpanded,
			HasOpenControlsPanel,
			IsControlsPanelOpen,
			_widgets.IsWidgetPanelVisible,
			InvalidateIsland);
		activity = new LiveActivityCoordinator(
			() => _settings,
			() => _islandWindows,
			audio,
			agents,
			backgroundServices,
			notifications,
			hud,
			shelf,
			capture,
			privacyConsentMonitor,
			PostToMainThread,
			InvalidateIsland,
			islandMetrics.NotificationSeconds,
			islandMetrics.HudSeconds);
		panelSnapshot = new PanelSnapshotCoordinator(
			_settingsCoordinator,
			_islandWindows,
			panelContent,
			proxyCoordinator,
			shelf,
			clipboard,
			notifications,
			demo,
			focus,
			weatherService,
			reminders,
			systemStats,
			_widgets,
			quickSettings,
			connectivity,
			power,
			audio,
			displayBrightnessController,
			capture,
			backgroundServices,
			phoneShare,
			privacyConsentMonitor,
			activity,
			_controlList,
			agents,
			_taskbarOverlays);
		settingsPreferences = new SettingsPreferencesCoordinator(
			_settingsCoordinator,
			_islandWindows,
			islandMetrics,
			cardRecorder,
			capture,
			_media,
			privacyConsentMonitor,
			audio,
			desktopWidgets,
			phoneShare,
			_widgets,
			activity.Camera,
			power,
			focus,
			clipboard,
			shelf,
			calendarSubscriptionService,
			WindowServices.Widgets,
			WindowServices.Settings,
			liquidMorph,
			weatherService,
			connectivityMonitor,
			websiteWidgetService,
			currencyRateService,
			proxyCoordinator,
			globalHotkeyService,
			updates,
			reminders,
			demo,
			_display,
			() => _taskbarLayout.GetTaskbarOverlays(),
			() => _taskbarPreviews.Controller,
			() => _frameLoop!.Redraw.Request(),
			window => _lifecycle!.ApplyAccessibilitySettings(window),
			(settings, previous) => backgroundServices.ApplyIntegrationSettings(settings, previous));
		_frameLoop = new FrameLoopCoordinator(
			_settingsStore,
			_islandWindows,
			liquidMorph,
			uptimeStopwatch,
			WindowServices.DragWatch,
			RequestShutdown,
			panelSnapshot.Build,
			() => settingsPreferences.ApplyPendingSettings(),
			now => activity.Tick(now),
			_settingsCoordinator.PersistActiveCardPanel,
			altTabRing,
			agents,
			audio,
			_cardWarmUp,
			capture,
			clipboard,
			connectivity,
			desktopSnow,
			desktopWidgets,
			_display,
			displayBrightnessController,
			activity.Downloads,
			backgroundServices.ExportWatcher,
			focus,
			graphicsRecovery,
			hud,
			idleFace,
			_media,
			memory,
			notifications,
			onboarding,
			_panelCoordinator,
			performance,
			phoneShare,
			power,
			quickSettings,
			reminders,
			shelf,
			systemStats,
			taskbarFlyouts,
			_taskbarLayout,
			_taskbarOverlays,
			_tray,
			_wallpaper,
			_widgets);

		_lifecycle = new LifecycleCoordinator(
			_settingsStore,
			_islandWindows,
			islandMetrics,
			WindowServices,
			liquidMorph,
			_display,
			_settingsCoordinator.CreateSettingsContext,
			_settingsCoordinator.QueueSettingsEdit,
			settingsPreferences.ApplySettings,
			() => settingsPreferences.ApplyPendingSettings(shuttingDown: true),
			settingsPreferences.RefreshLanguageFonts,
			() => _frameLoop.Redraw.Request(),
			HasOpenControlsPanel,
			_settingsCoordinator.OpenSettingsWindow,
			_settingsCoordinator.WarnUnsafeSurface,
			_settingsCoordinator.WarnUnsafeWallpaper,
			backgroundServices.WireBackgroundServices,
			_frameLoop,
			activity.ShowDownloadDoneHud,
			taskbarInput.AttachWindow,
			HandleGlobalHotkeyAction,
			isLowEndHardware,
			() => backgroundServices.PriceTicker,
			_tray,
			trayIconReader,
			taskbarGuard,
			power,
			audio,
			connectivity,
			displayBrightnessController,
			hud,
			shelf,
			clipboard,
			globalHotkeyService,
			calendarSubscriptionService,
			weatherService,
			connectivityMonitor,
			websiteWidgetService,
			currencyRateService,
			_widgets,
			privacyConsentMonitor,
			activity.Downloads,
			activity.Camera,
			shareSheetService,
			memory,
			updates,
			agents,
			onboarding,
			demo,
			cardRecorder,
			_taskbarLayout,
			_taskbarOverlays,
			_controlList,
			_wallpaper,
			desktopSnow,
			reminders,
			capture,
			_pinnedAppLauncher,
			backgroundServices.ExportWatcher,
			backgroundServices.NotifyEndpoint,
			phoneShare,
			proxyCoordinator,
			screenTimeTracker,
			desktopWidgets,
			systemStats,
			graphicsRecovery,
			notifications,
			_cardWarmUp,
			_media,
			altTabRing);
	}

	private static void OpenPath(string path) => NotificationCoordinator.OpenPath(path);
	private bool IsCardWarmUpStarted => _cardWarmUp.Started;

	private bool IsWallpaperRevealBlocked(double nowSeconds) => _wallpaper.IsRevealBlocked(nowSeconds);

	private void HandleIslandClick(IslandWindow window, Hit hit, float x, float y) => _panelClicks.HandleIslandClick(window, hit, x, y);

	private void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y) => _panelCoordinator.HandlePointerDrag(window, hit, x, y);

	private void HandleIslandMouseWheel(IslandWindow window, int delta) => _panelCoordinator.HandleIslandMouseWheel(window, delta);

	private void HandleIslandWheelScroll(IslandWindow window, int delta) => _panelCoordinator.HandleIslandWheelScroll(window, delta);

	private void ScheduleSettledRedraw() => _panelCoordinator.ScheduleSettledRedraw();

	private bool IsCardWarmUpActive(double nowSeconds) => _cardWarmUp.IsActive(nowSeconds);

	private void HandleWidgetClick(Hit hit) => _widgets.HandleClick(hit);

	private void HandleTimerClick(IslandHit kind) => _widgets.HandleTimerClick(kind);

	private IslandSide IslandSide => _taskbarLayout.Side;

	private int GetSideReservedHeight(MonitorInfo monitor, IslandSide side) => _taskbarLayout.GetSideReservedHeight(monitor, side);

	private bool UsesIslandTaskbarStyle() => _taskbarLayout.UsesIslandTaskbarStyle();

	private TaskbarOverlayList GetTaskbarOverlays() => _taskbarLayout.GetTaskbarOverlays();

	private bool HasTaskbarPointerInteraction() => _taskbarLayout.HasTaskbarPointerInteraction();

	private bool HasTaskbarDraggingPin() => _taskbarLayout.HasTaskbarDraggingPin();

	private bool ShouldUseCustomTaskbar() => _taskbarLayout.ShouldUseCustomTaskbar();

	private bool ShouldCaptureTaskbarGlass() => _taskbarLayout.ShouldCaptureTaskbarGlass();

	private void BindTaskbarOrdering(TaskbarOverlayController overlay) => _taskbarLayout.BindTaskbarOrdering(overlay);

	private void UpdateFlyoutTrayDrag(FlyoutDragEvent drag) => _taskbarLayout.UpdateFlyoutTrayDrag(drag);

	internal static IReadOnlyList<TrayIconState> ArrangeTrayIcons(IReadOnlyList<TrayIconState> icons, bool all,
		IReadOnlyList<string> order, IReadOnlyDictionary<string, bool> visibility) =>
		TaskbarLayoutCoordinator.ArrangeTrayIcons(icons, all, order, visibility);

	private IReadOnlyDictionary<string, string> GetStartMenuLaunchMap(BarPins pins, ShellState? shell) => _taskbarLayout.GetStartMenuLaunchMap(pins, shell);

	private void ResolvePinCommands(BarPins pins, ShellState shell) => _taskbarLayout.ResolvePinCommands(pins, shell);

	private void MutateTaskbarPins(Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>> mutate) => _taskbarLayout.MutateTaskbarPins(mutate);

	internal void RestoreTaskbarAndRemoveTrayIcon() => _tray.RestoreTaskbarAndRemoveTrayIcon();

	private IslandWindow IslandWindow => _islandWindows[0];

	internal bool OpenSettingsOnStartup { get => _lifecycle.OpenSettingsOnStartup; set => _lifecycle.OpenSettingsOnStartup = value; }

	internal int Run() => _lifecycle.Run();

	internal void Dispose() => _lifecycle.Dispose();

	internal void OpenSettingsFromExternalLaunch() => _settingsCoordinator.OpenSettingsFromExternalLaunch();

	private void RequestShutdown(string text) => _lifecycle.RequestShutdown(text);

	private void PostToMainThread(Action action) => _lifecycle.PostToMainThread(action);

	private void ApplyAccessibilitySettings(IslandWindow window) => _lifecycle.ApplyAccessibilitySettings(window);

	internal void ConfigureDemo(string? demoMode) => _lifecycle.ConfigureDemo(demoMode);

	private RedrawRequest _redraw => _frameLoop.Redraw;

	private PixelPoint _loopCursor => _frameLoop.Cursor;

	private bool _loopCursorValid => _frameLoop.CursorValid;

	private nint _loopForegroundWindow => _frameLoop.ForegroundWindow;

	private nint GetLoopForeignForegroundWindow() => _frameLoop.GetLoopForeignForegroundWindow();

	private bool _hasRenderedIsland => _frameLoop.HasRenderedIsland;

	private static bool TraceRenderLoop => FrameLoopCoordinator.TraceRenderLoop;

	private double GetScrollAwareFrameIntervalSeconds()
	{
		return _display.GetScrollAwareFrameIntervalSeconds();
	}

	private bool HasVisibleFullscreenIsland()
	{
		return _display.HasVisibleFullscreenIsland();
	}

	private bool HasForegroundFullscreenContent()
	{
		return _display.HasForegroundFullscreenContent();
	}

	private bool IsOnBatteryPower()
	{
		return _display.IsOnBatteryPower();
	}

	private void ForEachCardPanel(Action<CardPanelController> action)
	{
		_display.ForEachCardPanel(action);
	}

	private void InvalidateIsland()
	{
		_display.InvalidateIsland();
	}

}
