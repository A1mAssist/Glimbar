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

namespace Glimbar.App;

internal sealed partial class IslandController : IDisposable
{ private WindowServiceComposition WindowServices { get; } = new();

	private readonly AltTabRingCoordinator _altTabRing;

	private readonly LifecycleCoordinator _lifecycle;

	internal static readonly bool IsLowEndHardware = Environment.GetEnvironmentVariable("GLIMBAR_LOW_END") == "1" || global::Glimbar.Core.Media.Lyrics.HardwareCapabilityGate.IsAllowed(Environment.ProcessorCount, System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

	private readonly IslandMetrics _islandMetrics = IslandMetrics.Default;

	private readonly List<IslandWindow> _islandWindows = new List<IslandWindow>();

	private readonly bool _profileStart = StartupProfiler.RecordCheckpointAndContinue("fields begin");

	private readonly TrayIconReader _trayIconReader = new TrayIconReader();

	private readonly TaskbarGuard _taskbarGuard = new TaskbarGuard();

	private readonly bool _profileShellServices = StartupProfiler.RecordCheckpointAndContinue("media, tray, audio, OSD, taskbar, power");

	private readonly DisplayBrightnessController _displayBrightnessController = new DisplayBrightnessController();

	private readonly bool _profileDeviceServices = StartupProfiler.RecordCheckpointAndContinue("brightness, bluetooth, dongles, radios");

	private readonly bool _profileNotificationServices = StartupProfiler.RecordCheckpointAndContinue("notifications");

	private readonly GlobalHotkeyService _globalHotkeyService = new GlobalHotkeyService();

	private readonly CalendarSubscriptionService _calendarSubscriptionService = new CalendarSubscriptionService();

	private readonly WeatherService _weatherService = new WeatherService();

	private readonly ConnectivityMonitor _connectivityMonitor = new ConnectivityMonitor();

	private readonly WebsiteWidgetService _websiteWidgetService = new WebsiteWidgetService();

	private readonly CurrencyRateService _currencyRateService = new CurrencyRateService();

	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly RemindersCoordinator _reminders;
	private readonly OnboardingCoordinator _onboarding;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly UpdateCoordinator _updates;
	private readonly DemoCoordinator _demo;
	private readonly AgentsCoordinator _agents;
	private readonly WallpaperCoordinator _wallpaper;
	private readonly HudCoordinator _hud;
	private readonly NotificationCoordinator _notifications;
	private readonly FocusTimerCoordinator _focus;
	private readonly PanelCoordinator _panelCoordinator;
	private readonly PanelClickRouter _panelClicks;
	private readonly PanelContentCache _panelContent;
	private readonly CardWarmUpCoordinator _cardWarmUp;
	private readonly MediaCoordinator _media;
	private readonly CaptureCoordinator _capture;
	private readonly CardRecorderCoordinator _cardRecorder;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly WidgetCoordinator _widgets;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly DesktopSnowCoordinator _desktopSnow;
	private readonly IdleFaceCoordinator _idleFace;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly MemoryCoordinator _memory;
	private readonly GraphicsRecoveryCoordinator _graphicsRecovery;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly ControlListCoordinator _controlList;
	private readonly TaskbarSceneCoordinator _taskbarScenes;
	private readonly TaskbarPreviewCoordinator _taskbarPreviews;
	private readonly StartCoordinator _start;
	private readonly HotkeyCoordinator _hotkeys;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly TaskbarMenuCoordinator _taskbarMenu;
	private readonly TaskbarTooltipCoordinator _taskbarTooltips;
	private readonly TrayCoordinator _tray;
	private readonly TaskbarFlyoutCoordinator _taskbarFlyouts;
	private readonly ExpectedWindowCoordinator _expectedWindows;
	private readonly DisplayCoordinator _display;
	private readonly TaskbarInputCoordinator _taskbarInput;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly FrameLoopCoordinator _frameLoop;
	private readonly BackgroundServicesCoordinator _backgroundServices = null!;
	private readonly LiveActivityCoordinator _activity = null!;

	private readonly bool _profileWidgetServices = StartupProfiler.RecordCheckpointAndContinue("shelf, clipboard, hotkeys, calendar, weather, ping, sites, rates");

	private readonly ScreenTimeTracker _screenTimeTracker = new ScreenTimeTracker(Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "screen-time.json"));

	private IReadOnlyList<CalendarEvent> _calendarEvents = Array.Empty<CalendarEvent>();

	private readonly bool _profileSystemServices = StartupProfiler.RecordCheckpointAndContinue("screen time, lyrics, stats, fps, mic, sound check");

	private readonly PrivacyConsentMonitor _privacyConsentMonitor = new PrivacyConsentMonitor();

	private readonly ShareSheetService _shareSheetService = new ShareSheetService();

	private readonly Stopwatch _uptimeStopwatch = Stopwatch.StartNew();

	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly SettingsPreferencesCoordinator _settingsPreferences;

	private AppSettings _settings => _settingsCoordinator.Current;

	// Temporary runtime forward for Shutdown and untouched coordinator wiring; SettingsCoordinator owns the store.
	private RuntimeSettingsStore _settingsStore => _settingsCoordinator.Store;

	// Other domains still use these names through the controller; the Media coordinator owns them.
	private MediaSession _mediaSession => _media.Session;
	private LyricsService _lyricsService => _media.Lyrics;
	private LyricsDrawerWidget? _lyricsDrawer => _media.LyricsDrawer;
	private SKImage? _mediaArtwork => _media.Artwork;
	private int _mediaArtworkVersion => _media.ArtworkVersion;

	// Temporary forwarding to BackgroundServicesCoordinator and LiveActivityCoordinator for callers in Startup, Settings, RenderLoop and Shutdown.
	private ExportFolderWatcher _exportFolderWatcher => _backgroundServices.ExportWatcher;
	private NotifyEndpointServer _notifyEndpoint => _backgroundServices.NotifyEndpoint;
	private PriceTicker? _priceTicker => _backgroundServices.PriceTicker;
	private DownloadFolderWatcher _downloadFolderWatcher => _activity.Downloads;
	private CameraCaptureService _cameraCaptureService => _activity.Camera;
	private void WireBackgroundServices() => _backgroundServices.WireBackgroundServices();
	private void ApplyIntegrationSettings(AppSettings settings, AppSettings? previous) => _backgroundServices.ApplyIntegrationSettings(settings, previous);
	private void TickLiveActivity(double nowSeconds) => _activity.Tick(nowSeconds);
	private void ShowDownloadDoneHud(string name) => _activity.ShowDownloadDoneHud(name);

	// Temporary runtime bridges for other taskbar owners while they move off IslandController state.
	private TaskbarScene? _taskbarScene { get => _taskbarScenes.PrimaryScene; set => _taskbarScenes.PrimaryScene = value; }
	private BarInputs? _barInputs { get => _taskbarScenes.Inputs; set => _taskbarScenes.Inputs = value; }
	private Dictionary<TaskbarOverlayController, TaskbarScene> _taskbarScenesByOverlay => _taskbarScenes.ScenesByOverlay;
	private TaskbarPreviewController? _taskbarPreviewController => _taskbarPreviews.Controller;
	private PreviewTarget? _activePreviewTarget => _taskbarPreviews.ActiveTarget;

	private BarInputs UpdateBarInputs(double nowSeconds, out bool changed) => _taskbarScenes.UpdateBarInputs(nowSeconds, out changed);
	private BarPins GetBarPins() => _taskbarLayout.GetBarPins();
	internal static bool CanReuseTaskbarApps(BarInputs? previous, BarInputs next) => TaskbarSceneCoordinator.CanReuseTaskbarApps(previous, next);
	internal static bool CanReuseTaskbarLayout(TaskbarScene? previous, TaskbarScene next) => TaskbarSceneCoordinator.CanReuseTaskbarLayout(previous, next);
	internal TaskbarScene BuildTaskbarScene(BarInputs inputs) => _taskbarScenes.BuildTaskbarScene(inputs);
	private List<TaskbarApp> BuildAppsForMonitor(BarInputs inputs, TaskbarOverlayController? bar) => _taskbarScenes.BuildAppsForMonitor(inputs, bar);

	private static string BuildPreviewKey(TaskbarOverlayController bar, string appKey) => TaskbarPreviewCoordinator.BuildPreviewKey(bar, appKey);
	private static int IndexOfTaskbarApp(TaskbarScene scene, string appKey) => TaskbarPreviewCoordinator.IndexOfTaskbarApp(scene, appKey);
	private void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty) => _taskbarPreviews.TickTaskbarPreview(nowSeconds, frameDeltaSeconds, hasOpenFlyout, ref anyWindowDirty);
	private bool IsTaskbarPreviewAnimating() => _taskbarPreviews.IsTaskbarPreviewAnimating();
	private bool TickTaskbarPreviewController() => _taskbarPreviews.TickTaskbarPreviewController();
	private void DisposeTaskbarPreview() => _taskbarPreviews.DisposeTaskbarPreview();
	private void ResetTaskbarHover(string? title = null) => _taskbarPreviews.ResetTaskbarHover(title);

	// Taskbar, tray and shutdown callers still use these members; the Start coordinators own them.
	private PinnedAppLauncher _pinnedAppLauncher => _start.PinnedAppLauncher;

	private StartLaunch? _pendingStartLaunch
	{
		get => _start.PendingLaunch;
		set => _start.PendingLaunch = value;
	}

	private bool _startMenuClickTrackingEnabled
	{
		get => _start.StartMenuClickTrackingEnabled;
		set => _start.StartMenuClickTrackingEnabled = value;
	}

	private void OpenStartMenu() => _start.OpenStartMenu();
	private void TrackStartLaunch(double nowSeconds) => _start.TrackStartLaunch(nowSeconds);
	private bool CanShowStartMenuOverlay() => _start.CanShowStartMenuOverlay();
	private bool TryShowStartMenuFromTaskbarClick() => _start.TryShowStartMenuFromTaskbarClick();
	private bool TryOpenStartMenuWithinTimeout() => _start.TryOpenStartMenuWithinTimeout();
	private void LaunchPinnedApp(int index) => _start.LaunchPinnedApp(index);
	private void HandleGlobalHotkeyAction(string action) => _hotkeys.HandleGlobalHotkeyAction(action);

	// Other domains still use these names through the controller; the Taskbar overlay coordinator owns them.
	private TaskbarOverlayController? _primaryTaskbarOverlay => _taskbarOverlays.PrimaryOverlay;
	private List<TaskbarOverlayController> _secondaryTaskbarOverlays => _taskbarOverlays.SecondaryOverlays;
	private int _taskbarProgressMode => _taskbarOverlays.ProgressMode;
	private TaskbarShellHost? _taskbarShellHost => _taskbarOverlays.ShellHost;
	private NetworkStatusMonitor? _networkStatusMonitor => _taskbarOverlays.NetworkStatusMonitor;
	private TaskbarWorkAreaBroker _taskbarWorkAreaBroker => _taskbarOverlays.WorkAreaBroker;

	private readonly bool _profileActivityServices = StartupProfiler.RecordCheckpointAndContinue("downloads, privacy, camera, share, call, timer and the rest to here");

	private bool _hiddenByUser;

	private readonly bool _profileNoticeServices = StartupProfiler.RecordCheckpointAndContinue("notices and widgets");

	private readonly bool _profileMediaServices = StartupProfiler.RecordCheckpointAndContinue("music app, thumbnails and the rest to here");

	private volatile int _selectedHudNoticeIndex = -1;

	private bool _cardWarmUpWindowReady
	{
		get => _cardWarmUp.WindowReady;
		set => _cardWarmUp.WindowReady = value;
	}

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

	public IslandController()
	{
		DemoCoordinator demo = null!;
		_settingsCoordinator = new SettingsCoordinator(
			RuntimeSettingsStore.LoadStartupSettings(),
			_islandWindows,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => _notifications!.Show(title, body, onClick, seconds, glyph),
			WindowServices.Settings,
			WindowServices.Dialogs,
			_privacyConsentMonitor,
			tile => _widgets!.RenderWidgetTileAsync(tile),
			() => PostToMainThread(_desktopWidgets!.ClearDesktopWidgets),
			() => PostToMainThread(() => _desktopWidgets!.Arrange(null)),
			action => PostToMainThread(() =>
			{
				// The settings window has just minimized. Use the same actions as the island's capture library.
				if (action == IslandActionCatalog.Screenshot) _capture!.BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Screenshot);
				else if (action == IslandActionCatalog.ScreenRecord) _capture!.BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Recording);
			}),
			() => RequestShutdown("installing an update"),
			() => PostToMainThread(() => _clipboard!.ClearAll()),
			() => PostToMainThread(_onboarding!.StartTour),
			() => _globalHotkeyService.RegistrationResults,
			() => _media!.Session.GetSeenAppIds(),
			() => _audio!.HasVolumeFlyout,
			(settings, reminder) => _reminders!.AddToSettings(settings, reminder),
			(settings, onSave, initialText, onClosed) => _reminders!.ShowReminderEditor(settings, onSave, initialText, onClosed));
		_taskbarInput = new TaskbarInputCoordinator(
			() => _settings,
			() => _taskbarOverlays!,
			() => _taskbarScenes!,
			() => _taskbarLayout!,
			() => _taskbarFlyouts!,
			() => _start!,
			() => _quickSettings!,
			PostToMainThread,
			() => IslandWindow.Overlay.Handle,
			() => EnsureTaskbarShellHost(),
			() => _mediaSession.TogglePlayPause(),
			() => _focus!.Toggle(),
			app => _taskbarPreviews!.HandleTaskbarAppHover(app),
			app => _taskbarMenu!.TryActivateHiddenTaskbarApp(app),
			key => _taskbarMenu!.GetTaskbarWindowsForApp(key),
			(scene, slot, clickPoint) => _taskbarMenu!.HandleTaskbarSlotContextMenu(scene, slot, clickPoint),
			(items, onSelected, anchorPoint) => _taskbarMenu!.ShowTaskbarPopupMenu(items, onSelected, anchorPoint),
			(app, launch) => _taskbarMenu!.PinOrUnpinTaskbarApp(app, launch),
			(appKey, monitor) => _expectedWindows!.Track(appKey, monitor));
		_taskbarOverlays = new TaskbarOverlayCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			InvalidateIsland,
			PostToMainThread,
			() => _islandWindows,
			() => IslandWindow,
			() => WindowServices.StartMenu.IsOpen,
			() => _loopCursor,
			() => _loopCursorValid,
			() => _loopForegroundWindow,
			GetLoopForeignForegroundWindow,
			() => _taskbarMenu!.IsOpen,
			() => _taskbarPreviewController,
			() => _taskbarFlyouts!.HasOpenIconFlyout(),
			IsOnBatteryPower,
			() => _performance!.GetMotionFrameStepIntervalSeconds(),
			settings => _cardRecorder!.ResolveEffectiveSurface(settings),
			ShouldUseCustomTaskbar,
			UsesIslandTaskbarStyle,
			() => IslandSide,
			GetSideReservedHeight,
			ShouldCaptureTaskbarGlass,
			(rect, point) => rect.ContainsPoint(point.X, point.Y),
			(bar, foregroundWindow) => _taskbarFlyouts!.CheckTaskbarBarForeground(bar, foregroundWindow),
			(now, foregroundWindow) => _taskbarFlyouts!.UpdateFlyout(now, foregroundWindow),
			() => _tray!.ReleaseAllTrayHover(),
			(bar, open) => _tray!.RelayTrayHover(bar, open),
			bar => _tray!.IsTrayPopupShown(bar),
			DisposeTaskbarPreview,
			() => _taskbarFlyouts!.RestoreNotificationCenterPosition(),
			() => _tray!.ApplyTaskbarAutoHide(),
			_taskbarInput.LaunchTaskbarAppByName,
			_taskbarInput.HandleTaskbarClick,
			_taskbarInput.ActivateTaskbarSlot,
			_taskbarInput.IsTaskbarAppRunning,
			BindTaskbarOrdering,
			_taskbarInput.ReorderTaskbarPins,
			_taskbarInput.UnpinTaskbarSlot,
			_taskbarInput.PinDroppedTaskbarApps,
			(bar, press, delta) => _quickSettings!.HandleQuickVolumeWheel(bar, press, delta),
			_taskbarInput.SyncTaskbarNumberKeys,
			() => _taskbarLayout!.BeginWatchingPins(),
			_taskbarInput.DisableTaskbarNumberKeyboardHook,
			() => _taskbarLayout!.StopWatchingPins(),
			now => _taskbarLayout!.RefreshTaskbarPins(now),
			now => _expectedWindows!.Reconcile(now),
			TrackStartLaunch,
			() => _taskbarFlyouts!.RefreshOpenIconFlyout(),
			BuildTaskbarScene,
			BuildAppsForMonitor,
			UpdateBarInputs,
			(bar, slot, scene) => _taskbarTooltips!.GetTaskbarSlotTooltip(bar, slot, scene),
			TickTaskbarPreviewController,
			TickTaskbarPreview,
			IsTaskbarPreviewAnimating,
			() => _taskbarPreviewController?.ReapplyCaptureExclusion(),
			HasTaskbarPointerInteraction,
			() => _taskbarScenes!);
		_hud = new HudCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			InvalidateIsland,
			() => _redraw.Request(),
			PostToMainThread);
		_focus = new FocusTimerCoordinator(
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			ForEachCardPanel,
			tile => _widgets!.InvalidateWidgetTileCache(tile),
			InvalidateIsland,
			_hud.Show,
			_settingsCoordinator.QueueSettingsEdit,
			_islandMetrics.BatteryHudSeconds);
		_notifications = new NotificationCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			_islandMetrics.HudSeconds,
			_islandMetrics.NotificationSeconds,
			() => _islandWindows,
			_hud,
			InvalidateIsland,
			path => _shelf!.AddIncomingFile(path),
			() => _capture!.OpenRecordingLauncher(IslandWindow),
			CaptureCoordinator.GetCaptureGlassWarning,
			PostToMainThread);
		_connectivity = new DeviceConnectivityCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => _notifications.Show(title, body, null, 0f, glyph),
			_hud.Show,
			OpenPath,
			_islandMetrics.BatteryHudSeconds);
		_power = new PowerCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => _notifications.Show(title, body, null, 0f, glyph),
			(notification, onClick) => _notifications.Enqueue(notification, onClick),
			(notification, onClick) => _notifications.EnqueueHudNotice(notification, onClick),
			_hud.Show,
			row => WindowServices.Settings.SelectPowerPlanRow(row),
			_islandMetrics.HudSeconds,
			_islandMetrics.BatteryHudSeconds);
		_audio = new AudioCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			() => _redraw.Request(),
			_hud.Show,
			_notifications.Show,
			(notification, onClick) => _notifications.Enqueue(notification, onClick),
			(notification, onClick) => _notifications.EnqueueHudNotice(notification, onClick),
			OpenPath,
			IsCardPanelVisible,
			IsCardPanelExpanded,
			() => _privacyConsentMonitor.Snapshot,
			() => demo.Mode,
			HasOpenVolumeControl,
			CloseControlListIfOpen,
			() => _activity.HandleMicMuteChanged(),
			_islandMetrics.HudSeconds);
		_quickSettings = new QuickSettingsCoordinator(
			_settingsStore,
			_connectivity,
			_power,
			_audio,
			InvalidateIsland,
			_hud.Show,
			(notification, onClick) => _notifications.Enqueue(notification, onClick),
			(notification, onClick) => _notifications.EnqueueHudNotice(notification, onClick),
			PostToMainThread,
			() => _systemStats!.IsOverlayStripVisible(),
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost,
			bar => _taskbarScenes!.GetScene(bar),
			(bar, bounds) => _taskbarFlyouts!.BeginQuickSettingsPlacement(bar, bounds),
			(bar, bounds) => _taskbarFlyouts!.BeginNotificationCenterPlacement(bar, bounds),
			(items, onSelected, anchorPoint) => _taskbarMenu!.ShowTaskbarPopupMenu(items, onSelected, anchorPoint),
			() => ActiveTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			EnsureTaskbarShellHost,
			GetLoopForeignForegroundWindow,
			() => _primaryTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			() => IslandWindow.ForegroundWatcher.ForegroundProcessName,
			_islandMetrics.HudSeconds);
		_controlList = new ControlListCoordinator(
			_connectivity,
			_power,
			_quickSettings,
			IsCardPanelVisible,
			InvalidateIsland,
			OpenPath,
			_audio.CloseDevicePicker,
			() => _uptimeStopwatch.Elapsed.TotalSeconds);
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
			now => _focus.GetBarTimerText(now),
			now => _quickSettings.IsFocusAssistEnabled(now),
			now => _quickSettings.GetKeyboardSnapshot(now),
			() => _audio.VolumeSnapshot,
			() => _power.Snapshot,
			() => _networkStatusMonitor?.Snapshot ?? default,
			() => _taskbarLayout!.GetBarPins(),
			GetStartMenuLaunchMap,
			ArrangeTrayIcons);
		_connectivity.AttachListContext(() => _controlList.Kind);
		_taskbarLayout = new TaskbarLayoutCoordinator(
			_settingsStore,
			() => _islandWindows,
			() => _cardRecorder!.Active,
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			bar => _taskbarScenes.GetScene(bar),
			WindowServices.Popups,
			() => _openIconFlyout is { Kind: IconFlyoutKind.TrayIcons } flyout ? flyout.Bar : null,
			InvalidateIsland);
		_taskbarMenu = new TaskbarMenuCoordinator(
			_settingsStore,
			WindowServices.TrayMenu,
			_taskbarOverlays,
			_taskbarLayout,
			(appKey, monitor) => _expectedWindows!.Track(appKey, monitor),
			title => ResetTaskbarHover(title),
			_settingsCoordinator.QueueSettingsEdit,
			_settingsCoordinator.OpenSettingsSection,
			PostToMainThread);
		_media = new MediaCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandWindows,
			() => _redraw.Request(),
			InvalidateIsland,
			_settingsCoordinator.QueueSettingsEdit,
			(snapshot, now) => _idleFace!.UpdateMediaState(snapshot, now),
			() =>
			{
				if (_taskbarScenes.PrimaryScene is { } scene) scene.Extras.Artwork = null;
				foreach (var secondary in _taskbarScenes.ScenesByOverlay.Values) secondary.Extras.Artwork = null;
			},
			HasOpenMediaPanel,
			() => _focus.IsActive(),
			() => _audio.VolumeSnapshot,
			() => _audio.QueueMuteToggle(),
			ScheduleSettledRedraw,
			() => _notifications.GetHoveredNotice() is not null,
			enabled => _globalHotkeyService.SetDeleteHotkeyEnabled(enabled));
		_widgets = new WidgetCoordinator(
			_settingsStore,
			() => _islandWindows,
			PostToMainThread,
			() => _redraw.Request(),
			InvalidateIsland,
			_settingsCoordinator.OpenSettingsSection,
			_focus.Toggle,
			_focus.Timer,
			active => ForEachCardPanel(panel => panel.SetFocusTimerActive(active)),
			WindowServices.Widgets,
			WindowServices.TodoEditor,
			WindowServices.TextEditor,
			WindowServices.Calculator,
			_currencyRateService,
			_websiteWidgetService,
			_connectivityMonitor,
			_screenTimeTracker,
			_connectivity,
			BuildPanelContent,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _mediaSession.Snapshot.IsPlaying,
			visible => _backgroundServices.SetPriceTickerPanelVisible(visible));
		_desktopWidgets = new DesktopWidgetCoordinator(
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
			_focus.Timer,
			() => _display!.ChromaOnDesktopWidgets,
			BuildPanelContent,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			GetScrollAwareFrameIntervalSeconds,
			settings => _cardRecorder!.ResolveEffectiveSurface(settings),
			_weatherService,
			WindowServices.Widgets,
			TraceRenderLoop);
		_desktopSnow = new DesktopSnowCoordinator(
			_settingsStore,
			() => _islandWindows,
			WindowServices.Widgets,
			action =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays()) action(overlay);
			},
			tile => _desktopWidgets.GetDesktopWidgetSizeScale(tile),
			widgetName => _widgets.GetWidgetPixelScale(widgetName));
		_idleFace = new IdleFaceCoordinator(
			_settingsStore,
			() => _islandWindows,
			_privacyConsentMonitor,
			_weatherService,
			_power,
			() => _systemStats!.Current,
			_calendarSubscriptionService);
		StartupProfiler.RecordCheckpoint("App's fields made");
		_altTabRing = new AltTabRingCoordinator(
			() => _settings,
			() => _islandWindows,
			() => _display!.ProcessRuleSet,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			InvalidateIsland);
		_memory = new MemoryCoordinator(
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			IsCardWarmUpActive,
			() => _wallpaper!.LastAction,
			() => _islandWindows.Count,
			() => GetTaskbarOverlays().Count,
			() => _settings.DesktopWidgets.Count,
			InvalidateIsland,
			TraceRenderLoop);
		_systemStats = new SystemStatsCoordinator(
			() => _settings,
			() => _islandWindows,
			tile => _desktopWidgets.IsVisible(tile),
			_widgets.GetEnabledWidgetTiles,
			() => _idleFace.Kind,
			window => _idleFace.ShouldShow(window),
			() => _mediaSession.Snapshot.IsPlaying);
		_graphicsRecovery = new GraphicsRecoveryCoordinator(
			() => _islandWindows,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _wallpaper!.IsPlaying,
			_memory.TrimMemoryAndLog,
			_memory.LogMemoryFootprint,
			RequestShutdown,
			() =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays())
					overlay.CheckForAdapterChange();
			},
			() => _altTabRing.CheckForAdapterChange());
		_performance = new PerformanceDiagnosticsCoordinator(
			() => _settings,
			() => _islandWindows,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			IsOnBatteryPower,
			() => _cardRecorder!.Active,
			() => _wallpaper!.PlayingFrameRate,
			() => _wallpaper!.LastAction,
			window => _primaryTaskbarOverlay is not null &&
				_taskbarFlyouts!.IsFlyoutOnMonitor(window.Monitor.Bounds),
			_taskbarOverlays.ResetTaskbarOverlays,
			(captureGlass, snapshotSettled, cardShowing, atRest, now) =>
				_capture!.SyncCapturePolicy(captureGlass, snapshotSettled, cardShowing, atRest, now),
			(on, fps) => _phoneShare!.SetGlassEffect(on, fps),
			IsLowEndHardware,
			() => _settings.DesktopWidgets.Count(widget => _desktopWidgets.IsOnScreen(widget.Tile)),
			() => _primaryTaskbarOverlay is { } bar && !bar.IsHidden(),
			() => IslandWindow.PanelController.Mode,
			message => _memory.LogMemoryGrowth(message),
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
				double now = _uptimeStopwatch.Elapsed.TotalSeconds;
				return new LoopReportSample(
					Mode: window.PanelController.Mode.ToString(),
					Panel: window.PanelController.CurrentPanel.ToString(),
					OverlayActive: window.PanelController.OverlayActive,
					PanelAnimating: window.PanelController.IsAnimating,
					RendererNeedsRedraw: window.Renderer.NeedsRedraw,
					RendererNeedsAnimationFrame: window.Renderer.NeedsAnimationFrame,
					AnimationRequester: window.Renderer.AnimationRequester,
					StatsNeeded: _systemStats.NeedsSystemStats(),
					DownloadsPolling: _activity.NeedsDownloadPolling(),
					ActiveDuration: _audio.IsCallSessionActive,
					FocusTimerRunning: _focus.IsRunning(),
					IslandHidden: window.IsHidden,
					QuietSeconds: _memory.QuietSeconds(now));
			},
			(island, bar, ring) =>
			{
				IslandWindow window = IslandWindow;
				return new LoopSlowPassSample(
					IslandFrameTimings: island ? window.CompositionRenderer.DescribeFrameTimings() : "no frame",
					TaskbarFrameTimings: bar ? _primaryTaskbarOverlay?.FrameTimings ?? "" : "no frame",
					AltTabFrameTimings: ring ? _altTabRing.FrameTimings : "no frame",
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
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _altTabRing.IsSelecting,
			HasTaskbarDraggingPin,
			() => _taskbarMenu!.IsOpen,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			PostToMainThread,
			InvalidateIsland,
			_hud.RunAfterDelay,
			windowHandle => _taskbarShellHost?.CloseTaskWindow(windowHandle),
			_taskbarInput.ActivateTaskbarApp,
			() => EnsureTaskbarShellHost(),
			() => _mediaSession.Snapshot,
			() => _mediaSession.SkipPrevious(),
			() => _mediaSession.TogglePlayPause(),
			() => _mediaSession.SkipNext(),
			ShouldCaptureTaskbarGlass,
			() => _performance.GetMotionFrameStepIntervalSeconds(),
			IsOnBatteryPower);
		_taskbarTooltips = new TaskbarTooltipCoordinator(
			() => _settings,
			() => _mediaSession.Snapshot,
			() => _power.Snapshot.SecondsRemaining,
			() => _quickSettings.KeyboardLayoutName,
			() => _taskbarPreviews.Controller,
			() => _taskbarPreviews.ActiveTarget);
		_proxyCoordinator = new ProxyCoordinator(
			() => new ProxySurfaceState(
				IsCardPanelVisible(CardPanel.Proxy),
				_widgets.IsWidgetPanelVisibleFor(WidgetTiles.Proxy),
				_desktopWidgets.IsVisible(WidgetTiles.Proxy)),
			PostToMainThread,
			InvalidateIsland,
			widgetName => _desktopWidgets.InvalidateWidget(widgetName),
			() => _desktopWidgets.QueueTileRefresh(WidgetTiles.Proxy),
			_settingsCoordinator.OpenSettingsSection,
			() => _redraw.Request());
		_desktopWidgets.AttachProxy(_proxyCoordinator);
		_reminders = new RemindersCoordinator(
			() => _settings,
			_widgets.GetEnabledWidgetTiles,
			columnCount => ForEachCardPanel(panel => panel.UpdateWidgetColumnCount(columnCount)),
			_settingsCoordinator.QueueSettingsEdit,
			PostToMainThread,
			(title, message, glyph) => _notifications.Show(title, message, null, 0f, glyph),
			notification => _notifications.Enqueue(notification),
			(seconds, title) => _hud.Show(HudKind.Reminder, seconds, title),
			nowSeconds => _hud.CanShowReminder(nowSeconds),
			_hud.ClearReminder,
			subtitle => _islandWindows.ForEach(window => window.Renderer.ReminderSubtitle = subtitle),
			() => _redraw.Request(),
			InvalidateIsland,
			() => _hiddenByUser = false,
			() => ForEachCardPanel(panel => panel.SetForceSlim(false)),
			() => _islandWindows.Exists(window => window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel),
			WindowServices.ReminderDialog.ShowReminderEditor);
		_updates = new UpdateCoordinator(
			() => _settings,
			() => _lifecycle!.ShutdownReason,
			() => demo.Mode is not null,
			PostToMainThread,
			(title, body, action) => _notifications.Show(title, body, action, 8f, NoticeGlyph.Download),
			_settingsCoordinator.OpenSettingsSection);
		_onboarding = new OnboardingCoordinator(
			() => _settings,
			() => OpenSettingsOnStartup,
			() => demo.Mode,
			() =>
			{
				_settingsStore.Replace(_settings with { HasSeenWelcome = true });
			},
			action => _hud.RunAfterDelay(1500, action),
			PostToMainThread,
			_settingsCoordinator.CreateSettingsContext,
			_settingsCoordinator.QueueSettingsEdit,
			() =>
			{
				foreach (IslandWindow window in _islandWindows)
					window.SetHidden(true);
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(true);
				_hud.Hide();
			},
			() =>
			{
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(false);
				InvalidateIsland();
			},
			() => _taskbarScenes.PrimaryScene, WindowServices.WelcomeTour, WindowServices.Settings);
		_cardRecorder = new CardRecorderCoordinator(
			() => _settings,
			() => _islandWindows,
			InvalidateIsland,
			settings => _settingsPreferences!.ApplyThemeToSurfaces(settings),
			_taskbarOverlays.ResetTaskbarOverlays,
			PostToMainThread,
			_settingsStore.QueueEdit,
			_settingsCoordinator.OpenSettingsSection,
			(settings, onContinueWithoutCapture, onCaptureReady) => WindowServices.Dialogs.ShowBorderlessCapturePrompt(settings, onContinueWithoutCapture, onCaptureReady));
		_clipboard = new ClipboardCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandWindows,
			_islandMetrics.HudSeconds,
			InvalidateIsland,
			() => _phoneShare!.RefreshClipboard(),
			PostToMainThread,
			_hud.Show,
			_notifications.Show,
			_settingsStore.QueueEdit,
			snippets => WindowServices.Settings.RefreshClipboardSnippets(snippets));
		_shelf = new ShelfCoordinator(
			() => _settings,
			() => _islandWindows,
			() => IslandWindow,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			PostToMainThread,
			_notifications.Show,
			(window, fromPhone, nowSeconds) => _phoneShare!.Open(window, fromPhone, nowSeconds),
			paths => _shareSheetService.ShowShareSheet(paths));
		_capture = new CaptureCoordinator(
			() => _settings,
			() => _islandWindows,
			() => IslandWindow,
			HasVisibleFullscreenIsland,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			_islandMetrics.HudSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			_taskbarOverlays.ResetTaskbarOverlays,
			() => _performance!.UpdatePerformanceBudget(),
			PostToMainThread,
			_notifications.Show,
			OpenPath,
			path => _shelf.AddIncomingFile(path));
		_phoneShare = new PhoneShareCoordinator(
			() => _settings,
			() => demo.Mode,
			() => _shelf.ItemsSnapshot,
			() => _clipboard.HistoryEntries,
			() => _clipboard.CurrentEntryKey,
			_islandMetrics.ExpandedWidth,
			OpenPath,
			PostToMainThread,
			InvalidateIsland,
			settings => _settingsPreferences!.ReplaceSettings(settings),
			(title, message, glyph) => _notifications.Show(title, message, null, 0f, glyph),
			drawer =>
			{
				_settingsPreferences!.ApplyPhoneDrawerTheme(drawer, _settingsCoordinator.Current);
				(bool On, double Fps) glass = _performance.GlassCaptureState;
				drawer.SetGlassEffect(glass.On, glass.Fps);
			},
			path => _shelf.EnqueuePhoneFile(path),
			text => _clipboard.EnqueueIncomingText(text));
		demo = new DemoCoordinator(
			() => _settings,
			settings => _settingsCoordinator.Store.Set(settings),
			(settings, previous) => _settingsPreferences!.ApplySettings(settings, previous),
			() => _reminders.ApplyLayout(),
			_settingsCoordinator.OpenSettingsWindow,
			target => WindowServices.Settings.PendingSettingsTarget = target,
			() => _onboarding.StartTour(),
			text => _reminders.ShowNewReminderInput(text),
			reminder => _reminders.AddReminder(reminder),
			on => WindowServices.Widgets.UseWpfTopmostForWidgets = on,
			_desktopWidgets.Restore,
			ForEachCardPanel,
			_focus.Toggle,
			InvalidateIsland,
			index => _selectedHudNoticeIndex = index,
			seconds => _phoneShare.Open(IslandWindow, false, seconds),
			() => _phoneShare.ShowCloseConfirm(),
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			paths => _shelf.AddPathsBeingAdded(paths),
			paths => _shelf.RemovePathsBeingAdded(paths),
			paths => _shelf.AddPaths(paths),
			items => _clipboard.SeedTexts(items),
			(path, width, height) => _clipboard.SeedImage(path, width, height),
			paths => _clipboard.SeedFiles(paths),
			filter => _clipboard.SetFilter(filter),
			_backgroundServices.UpsertTiles,
			item => _notifications.Enqueue(item),
			(item, onClick) => _notifications.EnqueueHudNotice(item, onClick),
			device => _connectivity.SetConnectedBluetoothDevice(device),
			_hud.Show,
			_hud.RunAfterDelay,
			PostToMainThread);
		_demo = demo;
		_agents = new AgentsCoordinator(
			() => _settings,
			() => _demo.Mode == "agents",
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandMetrics.NotificationSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => _notifications.Show(title, body, onClick, seconds, glyph),
			WindowServices.TextEditor.ShowTextInputDialog);
		_wallpaper = new WallpaperCoordinator(
			() => _settings,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			() => _hasRenderedIsland,
			() => _primaryTaskbarOverlay is { } taskbar && !taskbar.IsHidden() && !_taskbarOverlays.HasRenderedPrimaryTaskbar,
			() => IsCardWarmUpStarted,
			_memory.TrimWorkingSet,
			InvalidateIsland,
			text => WindowServices.Settings.WallpaperStatusText = text,
			TraceRenderLoop);
		_start = new StartCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays.Count,
			_taskbarInput.GetTaskbarWindowHandle,
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>(),
			() => _taskbarProgressMode != 0,
			() => _taskbarInput.NumberKeyWindowHooked,
			IsWindowUnderCursor,
			TaskbarInputCoordinator.IsTaskbarInputTimely,
			(settings, anchor, actions, timing) => WindowServices.StartMenu.Toggle(settings, anchor, actions, timing),
			(settings, target, fallback) => WindowServices.Dialogs.ConfirmStoreAppUninstall(settings, target, fallback),
			MutateTaskbarPins,
			_settingsCoordinator.QueueSettingsEdit,
			() => _islandWindows,
			(title, body, onClick, seconds, glyph) => _notifications.Show(title, body, onClick, seconds, glyph),
			(settings, prompt, onSelected) => WindowServices.ApplicationPicker.ShowAppSlotPicker(settings, prompt, onSelected));
		_hotkeys = new HotkeyCoordinator(
			_start.LaunchPinnedApp,
			() => _hiddenByUser,
			hidden => _hiddenByUser = hidden,
			() => IslandWindow,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _mediaSession.TogglePlayPause(),
			_focus.Toggle,
			_audio.RequestMuteToggle,
			_audio.SwitchDefaultAudioOutput,
			_power.ShowPowerModeNotice,
			_clipboard.PickScreenColour,
			_capture.TakeScreenshot,
			_capture.ToggleScreenRecording,
			_reminders.ShowNewReminderInput,
			() =>
			{
				if (_notifications.GetHoveredNotice() is { } hovered)
					_notifications.RemoveNotice(hovered);
			},
			InvalidateIsland);

		_display = new DisplayCoordinator(
			_settingsStore,
			_islandWindows,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			_islandMetrics,
			() => _hiddenByUser,
			_settingsCoordinator.TrackActiveCardPanel,
			() => _primaryTaskbarOverlay != null,
			action =>
			{
				foreach (TaskbarOverlayController overlay in GetTaskbarOverlays()) action(overlay);
			},
			_taskbarOverlays.TickTaskbarGuard,
			_taskbarGuard.NotifyDisplayChanged,
			_displayBrightnessController,
			_graphicsRecovery,
			_desktopWidgets,
			_systemStats,
			_power,
			_notifications,
			_hud,
			_capture,
			_shelf,
			_controlList,
			_reminders,
			_focus,
			_demo,
			_media,
			() => _shareSheetService.IsAvailable,
			() => _redraw.Request(),
			HandleIslandClick,
			HandlePointerDrag,
			HandleIslandMouseWheel,
			HandleIslandWheelScroll,
			settings => _cardRecorder.ResolveEffectiveSurface(settings),
			SettingsPreferencesCoordinator.ApplyRendererPreferences,
			SettingsPreferencesCoordinator.ApplyPanelGeometry,
			ApplyAccessibilitySettings,
			TaskbarOverlayCoordinator.CollectScreenFacts);
		_panelContent = new PanelContentCache(
			_calendarSubscriptionService,
			_start.PinnedAppLauncher,
			_capture,
			_shelf,
			AudioCoordinator.CreateDemoCalendarEvents);
		_panelCoordinator = new PanelCoordinator(
			() => _settings,
			_islandWindows,
			_shelf,
			_clipboard,
			_audio,
			_displayBrightnessController,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			_ => _media.NoteMusicVolumeActivity(),
			_notifications,
			_quickSettings.SetNightLightStrength,
			_backgroundServices.SetBrightnessDragWindow,
			() => _hud.IsShowing(HudKind.Notification),
			_proxyCoordinator.HandleWheel,
			_proxyCoordinator.ResetNodeList,
			_proxyCoordinator.ScrollNodes,
			_controlList.ScrollBy,
			_capture.AccumulateWheel,
			_agents.ScrollPanel,
			() => _selectedHudNoticeIndex,
			index => _selectedHudNoticeIndex = index,
			() => _backgroundServices.HasTiles,
			enabled => ForEachCardPanel(cardPanel => cardPanel.SetTilesEnabled(enabled)),
			panel => IslandWindow.PanelController.SelectPanel(panel),
			() => _demo.Mode,
			() => _audio.SetCallPreview(true),
			seconds => IslandWindow.SetOpenWithGracePeriod(true, seconds, "the demo"));
		var controlClicks = new PanelControlClickHandler(
			_controlList,
			_quickSettings,
			_power,
			_audio,
			_connectivity);
		_panelClicks = new PanelClickRouter(
			_panelCoordinator,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			_proxyCoordinator.ResetNodeList,
			_proxyCoordinator.ScrollNodes,
			_proxyCoordinator.HandleClick,
			_settingsCoordinator.OpenSettingsSection,
			_media.HandleClick,
			_shelf.HandleClick,
			_clipboard.HandleClick,
			_notifications.ActivateHudNotice,
			_notifications.HandleClick,
			_notifications.Clear,
			HandleTimerClick,
			HandleWidgetClick,
			hit => _reminders.HandleClick(hit),
			_agents.HandlePanelHit,
			_start.SetPinnedAppSlot,
			_capture.HandlePanelClick,
			controlClicks.HandleControlClick,
			(window, hit) => _audio.HandleCallClick(window, hit,
				index => index >= 0 && index < _calendarEvents.Count ? _calendarEvents[index].Link : null),
			_capture.HandleShortcut);
		_cardWarmUp = new CardWarmUpCoordinator(
			() => _settings,
			IsLowEndHardware,
			IsWallpaperRevealBlocked,
			() => _hud.VisibleUntil,
			_islandWindows,
			_memory.CollectGarbageNow,
			_memory.TrimWorkingSet,
			_widgets.GetEnabledWidgetTiles,
			_islandMetrics,
			BuildPanelContent,
			() => new HudContent(_hud.Kind, _audio.VolumeSnapshot, _power.Snapshot,
				_displayBrightnessController.Snapshot, _connectivity.ConnectedBluetoothDevice, _notifications.CurrentHudNotification, _hud.Message, _clipboard.ScreenColour),
			() => _mediaSession.Snapshot,
			() => _mediaArtwork,
			_ => _widgets.LoadPhotoIfDue(),
			TraceRenderLoop);
		_tray = new TrayCoordinator(
			_settingsStore,
			WindowServices.TrayMenu,
			_pinnedAppLauncher,
			_focus,
			_reminders,
			_notifications,
			_settingsCoordinator.OpenSettingsWindow,
			RequestShutdown,
			LaunchPinnedApp,
			() => _redraw.Request(),
			_taskbarMenu.SetTaskbarMenuOpen,
			PostToMainThread,
			() =>
			{
				_hiddenByUser = false;
				_phoneShare.Open(IslandWindow, false, _uptimeStopwatch.Elapsed.TotalSeconds);
			},
			() => _taskbarShellHost,
			bar => _taskbarScenes.GetScene(bar),
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			_taskbarWorkAreaBroker,
			_taskbarGuard,
			_trayIconReader,
			() => _islandWindows.Any(islandWindow => islandWindow.HasSideAnchor),
			HasForegroundFullscreenContent);
		_taskbarFlyouts = new TaskbarFlyoutCoordinator(
			_settingsStore,
			WindowServices.Popups,
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost,
			bar => _taskbarScenes.GetScene(bar),
			() => _primaryTaskbarOverlay,
			() => _secondaryTaskbarOverlays,
			_taskbarInput.GetTaskbarWindowHandle,
			IndexOfTaskbarApp,
			TaskbarTooltipCoordinator.GetTaskbarAppDisplayName,
			_taskbarMenu.ShowTaskbarAppMenu,
			_taskbarMenu.TryActivateHiddenTaskbarApp,
			(app, foregroundWindow, shellHostWindow, actionLabel) => _taskbarInput.ExecuteTaskbarAppAction(app, foregroundWindow, shellHostWindow, actionLabel),
			() => ResetTaskbarHover((string?)null),
			UpdateFlyoutTrayDrag,
			_tray.RelayFlyoutTrayHover,
			_tray.ResetFlyoutTrayHover,
			PostToMainThread,
			_taskbarWorkAreaBroker);
		_expectedWindows = new ExpectedWindowCoordinator(
			() => _taskbarShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>(),
			() => _secondaryTaskbarOverlays.Count,
			_taskbarMenu.ResolveWindowProcessName,
			() => _uptimeStopwatch.Elapsed.TotalSeconds);
		_backgroundServices = new BackgroundServicesCoordinator(
			() => _settings,
			() => _islandWindows,
			_uptimeStopwatch,
			_audio,
			_cardRecorder,
			_performance,
			_wallpaper,
			_quickSettings,
			_controlList,
			_clipboard,
			_phoneShare,
			_shelf,
			_capture,
			_proxyCoordinator,
			_media,
			_agents,
			_notifications,
			_reminders,
			_start.PinnedAppLauncher,
			_hud,
			_displayBrightnessController,
			_calendarSubscriptionService,
			_display.ForEachCardPanel,
			IsCardPanelExpanded,
			HasOpenControlsPanel,
			IsControlsPanelOpen,
			_widgets.IsWidgetPanelVisible,
			InvalidateIsland);
		_activity = new LiveActivityCoordinator(
			() => _settings,
			() => _islandWindows,
			_audio,
			_agents,
			_backgroundServices,
			_notifications,
			_hud,
			_shelf,
			_capture,
			_privacyConsentMonitor,
			PostToMainThread,
			InvalidateIsland,
			_islandMetrics.NotificationSeconds,
			_islandMetrics.HudSeconds);
		_settingsPreferences = new SettingsPreferencesCoordinator(
			_settingsCoordinator,
			_islandWindows,
			_islandMetrics,
			_cardRecorder,
			_capture,
			_media,
			_privacyConsentMonitor,
			_audio,
			_desktopWidgets,
			_phoneShare,
			_widgets,
			_activity.Camera,
			_power,
			_focus,
			_clipboard,
			_shelf,
			_calendarSubscriptionService,
			WindowServices.Widgets,
			WindowServices.Settings,
			_weatherService,
			_connectivityMonitor,
			_websiteWidgetService,
			_currencyRateService,
			_proxyCoordinator,
			_globalHotkeyService,
			_updates,
			_reminders,
			_demo,
			_display,
			() => _taskbarLayout.GetTaskbarOverlays(),
			() => _taskbarPreviews.Controller,
			() => _frameLoop!.Redraw.Request(),
			window => _lifecycle!.ApplyAccessibilitySettings(window),
			(settings, previous) => _backgroundServices.ApplyIntegrationSettings(settings, previous));
		_frameLoop = new FrameLoopCoordinator(
			_settingsStore,
			_islandWindows,
			_uptimeStopwatch,
			WindowServices.DragWatch,
			RequestShutdown,
			BuildPanelContent,
			() => _settingsPreferences.ApplyPendingSettings(),
			now => _activity.Tick(now),
			_settingsCoordinator.PersistActiveCardPanel,
			_altTabRing,
			_agents,
			_audio,
			_cardWarmUp,
			_capture,
			_clipboard,
			_connectivity,
			_desktopSnow,
			_desktopWidgets,
			_display,
			_displayBrightnessController,
			_activity.Downloads,
			_backgroundServices.ExportWatcher,
			_focus,
			_graphicsRecovery,
			_hud,
			_idleFace,
			_media,
			_memory,
			_notifications,
			_onboarding,
			_panelCoordinator,
			_performance,
			_phoneShare,
			_power,
			_quickSettings,
			_reminders,
			_shelf,
			_systemStats,
			_taskbarFlyouts,
			_taskbarLayout,
			_taskbarOverlays,
			_tray,
			_wallpaper,
			_widgets);

		_lifecycle = new LifecycleCoordinator(
			_settingsStore,
			_islandWindows,
			_islandMetrics,
			WindowServices,
			_display,
			_settingsCoordinator.CreateSettingsContext,
			_settingsCoordinator.QueueSettingsEdit,
			_settingsPreferences.ApplySettings,
			() => _settingsPreferences.ApplyPendingSettings(shuttingDown: true),
			_settingsPreferences.RefreshLanguageFonts,
			() => _frameLoop.Redraw.Request(),
			HasOpenControlsPanel,
			_settingsCoordinator.OpenSettingsWindow,
			_settingsCoordinator.WarnUnsafeSurface,
			_settingsCoordinator.WarnUnsafeWallpaper,
			_backgroundServices.WireBackgroundServices,
			_frameLoop,
			_activity.ShowDownloadDoneHud,
			_taskbarInput.AttachWindow,
			HandleGlobalHotkeyAction,
			IsLowEndHardware,
			() => _backgroundServices.PriceTicker,
			_tray,
			_trayIconReader,
			_taskbarGuard,
			_power,
			_audio,
			_connectivity,
			_displayBrightnessController,
			_hud,
			_shelf,
			_clipboard,
			_globalHotkeyService,
			_calendarSubscriptionService,
			_weatherService,
			_connectivityMonitor,
			_websiteWidgetService,
			_currencyRateService,
			_widgets,
			_privacyConsentMonitor,
			_activity.Downloads,
			_activity.Camera,
			_shareSheetService,
			_memory,
			_updates,
			_agents,
			_onboarding,
			_demo,
			_cardRecorder,
			_taskbarLayout,
			_taskbarOverlays,
			_controlList,
			_wallpaper,
			_desktopSnow,
			_reminders,
			_capture,
			_pinnedAppLauncher,
			_backgroundServices.ExportWatcher,
			_backgroundServices.NotifyEndpoint,
			_phoneShare,
			_proxyCoordinator,
			_screenTimeTracker,
			_desktopWidgets,
			_systemStats,
			_graphicsRecovery,
			_notifications,
			_cardWarmUp,
			_media,
			_altTabRing);
	}

	private static void OpenPath(string path) => NotificationCoordinator.OpenPath(path);
	private bool IsCardWarmUpStarted => _cardWarmUp.Started;

	private bool IsWallpaperRevealBlocked(double nowSeconds) => _wallpaper.IsRevealBlocked(nowSeconds);

	private PanelContent BuildPanelContent(double nowSeconds)
	{
		_proxyCoordinator.RefreshRelevance();
		var now = DateTimeOffset.Now;
		_shelf.SyncRenderedItems();
		_clipboard.EnsurePanelSnapshot();
		var notices = _notifications.UpdatePanelNotices();
		_calendarEvents = _panelContent.GetCalendarEvents(now, _demo.Mode, _calendarEvents);
		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsFullscreenOrGame)
			{
				fullscreen = true;
				break;
			}
		}
		var call = _audio.BuildCallState(nowSeconds, _backgroundServices.CurrentEventRemaining);
		var quotes = _backgroundServices.PriceTicker?.GetQuotes() ?? Array.Empty<Quote>();
		bool recording = _capture.IsRecording;
		return _panelContent.Build(new PanelContentInputs
		{
			NowSeconds = nowSeconds,
			Now = now,
			Settings = _settings,
			DemoMode = _demo.Mode,
			Timer = _focus.Timer,
			ShelfItems = _shelf.RenderedItems,
			ShelfDragOver = _shelf.IsDragOver,
			ShelfScroll = _shelf.PanelScroll,
			ClipboardEntries = _clipboard.Entries,
			ClipboardScroll = _clipboard.ScrollOffset,
			ClipboardCurrent = _clipboard.CurrentEntryKey,
			ClipboardCopied = _clipboard.CopiedText(nowSeconds),
			ClipboardFilter = _clipboard.Filter,
			Notices = notices,
			NoticesScroll = _notifications.ScrollOffset,
			NoticeFronts = _notifications.NoticeFronts,
			NoticeExpanded = _notifications.NoticeExpanded,
			SelectedNotice = _notifications.SelectedNotice,
			Events = _calendarEvents,
			Weather = _weatherService.WeatherSnapshot,
			Reminders = _reminders.GetPanelState(now),
			Stats = _systemStats.Current,
			Widgets = _widgets.GetEnabledWidgetTiles(_settings),
			Fps = fullscreen ? _systemStats.GetSmoothedFps() : null,
			FrameTimes = fullscreen && _settings.OverlayFrametime ? _systemStats.FrameTimes : null,
			OverlayItems = _settings.OverlayItems,
			Call = call,
			RecordingActive = recording || DemoEnvironment.Recording,
			RecordingStartedSeconds = recording ? _capture.RecordingStartTimeSeconds : 0,
			Ticker = quotes,
			PriceTicker = _backgroundServices.PriceTicker,
			Tiles = _backgroundServices.Tiles,
			Phone = _demo.Mode == "phone" ? _phoneShare.DemoState with { Receiving = _phoneShare.Receiving } : _phoneShare.GetShareState(),
			Controls = BuildControlsState(),
			Downloads = _activity.ActiveDownloads,
			DownloadsActive = _activity.HasActiveDownloads(),
			TaskbarWindows = _taskbarShellHost?.ShellState.Windows,
			Exports = _backgroundServices.ActiveExports,
			Privacy = _privacyConsentMonitor.Snapshot,
			PrivacyApps = _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.FilteredSensorUses : null,
			CameraFrame = _activity.CameraFrame,
			CameraState = _activity.CameraState,
			CallPreview = _audio.CallPreview,
			Picker = _audio.Picker,
			ControlListKind = _controlList.Kind,
			ControlListRows = _controlList.DisplayRows,
			ControlListMessage = _controlList.Message,
			ControlListScroll = _controlList.Scroll,
			Agents = _agents.GetPanelState(),
			Extras = _widgets.BuildWidgetExtras(now),
			ShelfSelect = _shelf.Selection,
			Proxy = _demo.Mode == "proxy" ? ProxyCoordinator.CreateDemoSnapshot(nowSeconds) : _proxyCoordinator.Snapshot,
			ProxyListOpen = _proxyCoordinator.NodeListOpen,
			ProxyScroll = _proxyCoordinator.NodeScroll
		});
	}

	private ControlsState BuildControlsState() => new(
		Brightness: _displayBrightnessController.Snapshot,
		Volume: _audio.VolumeSnapshot,
		NightLight: _quickSettings.NightLightEnabled,
		NightLightAvailable: _quickSettings.NightLightAvailable,
		Bluetooth: _connectivity.BluetoothOn,
		BluetoothAvailable: _connectivity.BluetoothAvailable,
		WiFi: _connectivity.WifiOn,
		WiFiAvailable: _connectivity.WifiAvailable,
		FocusAssist: _quickSettings.FocusAssist,
		FocusAssistAvailable: _quickSettings.FocusAssistAvailable,
		Power: _power.Snapshot,
		PowerMode: _power.PowerModeText,
		BatteryDetail: _power.BatteryDetail,
		Tiles: _quickSettings.BuildControlTiles(),
		OutputName: _audio.OutputName,
		InputName: _audio.InputName,
		Mic: _audio.MicSnapshot,
		NightLightStrength: _quickSettings.NightLightStrength,
		Plans: _power.SelectedPlanRow);

	private void HandleIslandClick(IslandWindow window, Hit hit, float x, float y) => _panelClicks.HandleIslandClick(window, hit, x, y);

	private void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y) => _panelCoordinator.HandlePointerDrag(window, hit, x, y);

	private void HandleIslandMouseWheel(IslandWindow window, int delta) => _panelCoordinator.HandleIslandMouseWheel(window, delta);

	private void HandleIslandWheelScroll(IslandWindow window, int delta) => _panelCoordinator.HandleIslandWheelScroll(window, delta);

	private void ScheduleSettledRedraw() => _panelCoordinator.ScheduleSettledRedraw();

	private void EnsureIslandOnTop(IslandWindow window) => PanelCoordinator.EnsureIslandOnTop(window);

	private void OpenPendingCardPanel() => _panelCoordinator.OpenPendingCardPanel();

	private bool IsCardWarmUpActive(double nowSeconds) => _cardWarmUp.IsActive(nowSeconds);

	private void WarmUpCardPanels(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy) => _cardWarmUp.WarmUpCardPanels(nowSeconds, anyWindowDirty, anyWindowBusy);

	private void WarmUpSingleCardPanel(double nowSeconds, IslandWindow? window) => _cardWarmUp.WarmUpSingleCardPanel(nowSeconds, window);

	private void ReleaseWarmUpSessions() => _cardWarmUp.Dispose();

	private void HandleWidgetClick(Hit hit) => _widgets.HandleClick(hit);

	private void HandleTimerClick(IslandHit kind) => _widgets.HandleTimerClick(kind);

	// Temporary forwarding to TaskbarLayoutCoordinator for partials outside the taskbar layout domain.
	// Remove each member once its outside call sites use _taskbarLayout directly.
	private BarPins? _barPins { get => _taskbarLayout.CachedPins; set => _taskbarLayout.CachedPins = value; }

	private FileSystemWatcher? _taskbarPinWatcher { get => _taskbarLayout.PinWatcher; set => _taskbarLayout.PinWatcher = value; }

	private bool _taskbarPinsDirty { get => _taskbarLayout.PinsDirty; set => _taskbarLayout.PinsDirty = value; }

	private double _nextTaskbarPinCheckAt { get => _taskbarLayout.NextPinCheckAt; set => _taskbarLayout.NextPinCheckAt = value; }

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

	private void ReconcileTaskbarPins() => _taskbarLayout.ReconcileTaskbarPins();

	private FileSystemWatcher? CreateTaskbarPinWatcher() => _taskbarLayout.CreateTaskbarPinWatcher();

	private void ResolvePinCommands(BarPins pins, ShellState shell) => _taskbarLayout.ResolvePinCommands(pins, shell);

	private void MutateTaskbarPins(Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>> mutate) => _taskbarLayout.MutateTaskbarPins(mutate);

	// Temporary forwarding: TaskbarOrdering's tray drag and StartupExceptionHandlers still reach these through the controller.
	private TaskbarFlyoutCoordinator.OpenFlyout? _openIconFlyout => _taskbarFlyouts.OpenIconFlyout;

	public void RestoreTaskbarAndRemoveTrayIcon() => _tray.RestoreTaskbarAndRemoveTrayIcon();

	// Temporary runtime forwards for untouched partials; LifecycleCoordinator owns startup and shutdown.
	private IslandWindow IslandWindow => _islandWindows[0];

	public bool OpenSettingsOnStartup { get => _lifecycle.OpenSettingsOnStartup; set => _lifecycle.OpenSettingsOnStartup = value; }

	public int Run() => _lifecycle.Run();

	public void Dispose() => _lifecycle.Dispose();

	internal void OpenSettingsFromExternalLaunch() => _settingsCoordinator.OpenSettingsFromExternalLaunch();

	private void RequestShutdown(string text) => _lifecycle.RequestShutdown(text);

	private void PostToMainThread(Action action) => _lifecycle.PostToMainThread(action);

	private void ApplyAccessibilitySettings(IslandWindow window) => _lifecycle.ApplyAccessibilitySettings(window);

	internal void ConfigureDemo(string? demoMode) => _lifecycle.ConfigureDemo(demoMode);

	// Temporary runtime forwarders for untouched partials; DisplayCoordinator owns this state and behavior.
	private bool _chromaActive => _display.ChromaActive;

	private bool _chromaOnIslandOrBar => _display.ChromaOnIslandOrBar;

	// Temporary forwards while other domains still reach render-loop state through the controller.
	private RedrawRequest _redraw => _frameLoop.Redraw;

	private ConcurrentQueue<Action> _pendingUiActions => _frameLoop.PendingUiActions;

	private PixelPoint _loopCursor => _frameLoop.Cursor;

	private bool _loopCursorValid => _frameLoop.CursorValid;

	private nint _loopForegroundWindow => _frameLoop.ForegroundWindow;

	private nint GetLoopForeignForegroundWindow() => _frameLoop.GetLoopForeignForegroundWindow();

	private bool _hasRenderedIsland => _frameLoop.HasRenderedIsland;

	private static bool TraceRenderLoop => FrameLoopCoordinator.TraceRenderLoop;

	private bool _displayRebuildPending
	{
		get => _display.DisplayRebuildPending;
		set => _display.DisplayRebuildPending = value;
	}

	private double _displayRebuildAt
	{
		get => _display.DisplayRebuildAt;
		set => _display.DisplayRebuildAt = value;
	}

	private double _monitorRecheckAt
	{
		get => _display.MonitorRecheckAt;
		set => _display.MonitorRecheckAt = value;
	}

	private double GetAnimationClockFrameIntervalSeconds()
	{
		return _display.GetAnimationClockFrameIntervalSeconds();
	}

	private void TickAnimationClock(double nowSeconds)
	{
		_display.TickAnimationClock(nowSeconds);
	}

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

	private void UpdateIslandPlacement(IslandWindow window, bool windowDragged)
	{
		_display.UpdateIslandPlacement(window, windowDragged);
	}

	private static float ComputeOverlayStripWidth(AppSettings settings, IslandWindow window)
	{
		return DisplayCoordinator.ComputeOverlayStripWidth(settings, window);
	}

	private void CreateIslandWindows()
	{
		_display.CreateIslandWindows();
	}

	private void RebuildIslandLayout(bool fullRebuild = true)
	{
		_display.RebuildIslandLayout(fullRebuild);
	}

	private void CheckPrimaryMonitorBounds()
	{
		_display.CheckPrimaryMonitorBounds();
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
