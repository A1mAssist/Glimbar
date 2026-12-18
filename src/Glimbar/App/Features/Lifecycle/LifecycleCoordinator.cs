using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Tray;
using Glimbar.App.Features.Updates;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using Microsoft.Win32;

namespace Glimbar.App.Features.Lifecycle;

internal sealed class LifecycleCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly List<IslandWindow> _islandWindows;
	private readonly IslandMetrics _islandMetrics;
	private readonly WindowServiceComposition _windowServices;
	private readonly DisplayCoordinator _display;
	private readonly Func<SettingsContext> _createSettingsContext;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action<AppSettings, AppSettings?> _applySettings;
	private readonly Action _applyPendingSettingsOnShutdown;
	private readonly Action<AppSettings> _refreshLanguageFonts;
	private readonly Action _requestRedraw;
	private readonly Func<bool> _hasOpenControlsPanel;
	private readonly Action _openSettingsWindow;
	private readonly Action _warnUnsafeSurface;
	private readonly Action _warnUnsafeWallpaper;
	private readonly Action _wireBackgroundServices;
	private readonly Action _runRenderLoop;
	private readonly Action<string> _showDownloadDoneHud;
	private readonly Action<int> _handleTaskbarHookMessage;
	private readonly Action<string> _handleGlobalHotkeyAction;
	private readonly bool _isLowEndHardware;
	private readonly Func<PriceTicker?> _priceTicker;

	private readonly TrayCoordinator _tray;
	private readonly TrayIconReader _trayIconReader;
	private readonly TaskbarGuard _taskbarGuard;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly HudCoordinator _hud;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly GlobalHotkeyService _globalHotkeyService;
	private readonly CalendarSubscriptionService _calendarSubscriptionService;
	private readonly WeatherService _weatherService;
	private readonly ConnectivityMonitor _connectivityMonitor;
	private readonly WebsiteWidgetService _websiteWidgetService;
	private readonly CurrencyRateService _currencyRateService;
	private readonly WidgetCoordinator _widgets;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
	private readonly DownloadFolderWatcher _downloadFolderWatcher;
	private readonly CameraCaptureService _cameraCaptureService;
	private readonly ShareSheetService _shareSheetService;
	private readonly MemoryCoordinator _memory;
	private readonly UpdateCoordinator _updates;
	private readonly AgentsCoordinator _agents;
	private readonly OnboardingCoordinator _onboarding;
	private readonly DemoCoordinator _demo;
	private readonly CardRecorderCoordinator _cardRecorder;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly ControlListCoordinator _controlList;
	private readonly WallpaperCoordinator _wallpaper;
	private readonly DesktopSnowCoordinator _desktopSnow;
	private readonly RemindersCoordinator _reminders;
	private readonly CaptureCoordinator _capture;
	private readonly PinnedAppLauncher _pinnedAppLauncher;
	private readonly ExportFolderWatcher _exportFolderWatcher;
	private readonly NotifyEndpointServer _notifyEndpoint;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly ScreenTimeTracker _screenTimeTracker;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly GraphicsRecoveryCoordinator _graphicsRecovery;
	private readonly NotificationCoordinator _notifications;
	private readonly CardWarmUpCoordinator _cardWarmUp;
	private readonly MediaCoordinator _media;
	private readonly AltTabRingCoordinator _altTabRing;

	private PackageChangeMonitor? _packageChangeMonitor;
	private readonly ConcurrentQueue<Action> _pendingUiActions = new ConcurrentQueue<Action>();
	private volatile bool _renderLoopRunning = true;
	private string _shutdownReason = "";

	internal LifecycleCoordinator(
		RuntimeSettingsStore settingsStore,
		List<IslandWindow> islandWindows,
		IslandMetrics islandMetrics,
		WindowServiceComposition windowServices,
		DisplayCoordinator display,
		Func<SettingsContext> createSettingsContext,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action<AppSettings, AppSettings?> applySettings,
		Action applyPendingSettingsOnShutdown,
		Action<AppSettings> refreshLanguageFonts,
		Action requestRedraw,
		Func<bool> hasOpenControlsPanel,
		Action openSettingsWindow,
		Action warnUnsafeSurface,
		Action warnUnsafeWallpaper,
		Action wireBackgroundServices,
		Action runRenderLoop,
		Action<string> showDownloadDoneHud,
		Action<int> handleTaskbarHookMessage,
		Action<string> handleGlobalHotkeyAction,
		bool isLowEndHardware,
		Func<PriceTicker?> priceTicker,
		TrayCoordinator tray,
		TrayIconReader trayIconReader,
		TaskbarGuard taskbarGuard,
		PowerCoordinator power,
		AudioCoordinator audio,
		DeviceConnectivityCoordinator connectivity,
		DisplayBrightnessController displayBrightnessController,
		HudCoordinator hud,
		ShelfCoordinator shelf,
		ClipboardCoordinator clipboard,
		GlobalHotkeyService globalHotkeyService,
		CalendarSubscriptionService calendarSubscriptionService,
		WeatherService weatherService,
		ConnectivityMonitor connectivityMonitor,
		WebsiteWidgetService websiteWidgetService,
		CurrencyRateService currencyRateService,
		WidgetCoordinator widgets,
		PrivacyConsentMonitor privacyConsentMonitor,
		DownloadFolderWatcher downloadFolderWatcher,
		CameraCaptureService cameraCaptureService,
		ShareSheetService shareSheetService,
		MemoryCoordinator memory,
		UpdateCoordinator updates,
		AgentsCoordinator agents,
		OnboardingCoordinator onboarding,
		DemoCoordinator demo,
		CardRecorderCoordinator cardRecorder,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarOverlayCoordinator taskbarOverlays,
		ControlListCoordinator controlList,
		WallpaperCoordinator wallpaper,
		DesktopSnowCoordinator desktopSnow,
		RemindersCoordinator reminders,
		CaptureCoordinator capture,
		PinnedAppLauncher pinnedAppLauncher,
		ExportFolderWatcher exportFolderWatcher,
		NotifyEndpointServer notifyEndpoint,
		PhoneShareCoordinator phoneShare,
		ProxyCoordinator proxyCoordinator,
		ScreenTimeTracker screenTimeTracker,
		DesktopWidgetCoordinator desktopWidgets,
		SystemStatsCoordinator systemStats,
		GraphicsRecoveryCoordinator graphicsRecovery,
		NotificationCoordinator notifications,
		CardWarmUpCoordinator cardWarmUp,
		MediaCoordinator media,
		AltTabRingCoordinator altTabRing)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_islandMetrics = islandMetrics;
		_windowServices = windowServices;
		_display = display;
		_createSettingsContext = createSettingsContext;
		_queueSettingsEdit = queueSettingsEdit;
		_applySettings = applySettings;
		_applyPendingSettingsOnShutdown = applyPendingSettingsOnShutdown;
		_refreshLanguageFonts = refreshLanguageFonts;
		_requestRedraw = requestRedraw;
		_hasOpenControlsPanel = hasOpenControlsPanel;
		_openSettingsWindow = openSettingsWindow;
		_warnUnsafeSurface = warnUnsafeSurface;
		_warnUnsafeWallpaper = warnUnsafeWallpaper;
		_wireBackgroundServices = wireBackgroundServices;
		_runRenderLoop = runRenderLoop;
		_showDownloadDoneHud = showDownloadDoneHud;
		_handleTaskbarHookMessage = handleTaskbarHookMessage;
		_handleGlobalHotkeyAction = handleGlobalHotkeyAction;
		_isLowEndHardware = isLowEndHardware;
		_priceTicker = priceTicker;
		_tray = tray;
		_trayIconReader = trayIconReader;
		_taskbarGuard = taskbarGuard;
		_power = power;
		_audio = audio;
		_connectivity = connectivity;
		_displayBrightnessController = displayBrightnessController;
		_hud = hud;
		_shelf = shelf;
		_clipboard = clipboard;
		_globalHotkeyService = globalHotkeyService;
		_calendarSubscriptionService = calendarSubscriptionService;
		_weatherService = weatherService;
		_connectivityMonitor = connectivityMonitor;
		_websiteWidgetService = websiteWidgetService;
		_currencyRateService = currencyRateService;
		_widgets = widgets;
		_privacyConsentMonitor = privacyConsentMonitor;
		_downloadFolderWatcher = downloadFolderWatcher;
		_cameraCaptureService = cameraCaptureService;
		_shareSheetService = shareSheetService;
		_memory = memory;
		_updates = updates;
		_agents = agents;
		_onboarding = onboarding;
		_demo = demo;
		_cardRecorder = cardRecorder;
		_taskbarLayout = taskbarLayout;
		_taskbarOverlays = taskbarOverlays;
		_controlList = controlList;
		_wallpaper = wallpaper;
		_desktopSnow = desktopSnow;
		_reminders = reminders;
		_capture = capture;
		_pinnedAppLauncher = pinnedAppLauncher;
		_exportFolderWatcher = exportFolderWatcher;
		_notifyEndpoint = notifyEndpoint;
		_phoneShare = phoneShare;
		_proxyCoordinator = proxyCoordinator;
		_screenTimeTracker = screenTimeTracker;
		_desktopWidgets = desktopWidgets;
		_systemStats = systemStats;
		_graphicsRecovery = graphicsRecovery;
		_notifications = notifications;
		_cardWarmUp = cardWarmUp;
		_media = media;
		_altTabRing = altTabRing;
	}

	private AppSettings _settings => _settingsStore.Current;

	internal bool OpenSettingsOnStartup { get; set; }

	internal string ShutdownReason => _shutdownReason;

	internal bool RenderLoopRunning => _renderLoopRunning;

	internal ConcurrentQueue<Action> PendingUiActions => _pendingUiActions;

	internal void ConfigureDemo(string? demoMode) => _demo.Mode = demoMode;

	internal void RequestShutdown(string text)
	{
		Interlocked.CompareExchange(ref _shutdownReason, text, "");
		_windowServices.Settings.SkipSettingsPreload = true;
		_renderLoopRunning = false;
	}

	internal void PostToMainThread(Action action)
	{
		_pendingUiActions.Enqueue(action);
		_display.InvalidateIsland();
	}

	internal int Run()
	{
		StartupProfiler.RecordCheckpoint("Run");
		_display.CreateIslandWindows();
		StartupProfiler.RecordCheckpoint("islands built");
		StartupProfiler.FlushCheckpoints();

		var window = _islandWindows[0];
		LogDisplayAdapter(window);
		SubscribeShellEvents(window);
		StartMediaAndScheduleWarmUp();
		StartDeviceMonitors();
		StartShellIntegrations(window);
		StartShelfAndClipboard(window);
		SubscribeHotkeysAndWidgets(window);
		StartPrivacyAndSharing(window);
		_wireBackgroundServices();
		_cardRecorder.Subscribe();
		_applySettings(_settings, null);
		StartupRegistration.RepairStartupPath();
		if (OpenSettingsOnStartup)
		{
			_openSettingsWindow();
		}
		_onboarding.InitializeFirstRun();
		_warnUnsafeSurface();
		_warnUnsafeWallpaper();
		_demo.Run();
		_updates.Start();
		_runRenderLoop();
		_updates.PrepareAutomaticUpdateOnExit();
		AppLogger.Log("Glimbar ends: " + ((_shutdownReason.Length > 0) ? _shutdownReason : "the loop stopped with no reason given"));
		return 0;
	}

	private void LogDisplayAdapter(IslandWindow window)
	{
		string value;
		if (window.CompositionRenderer.UsesSoftwareAdapter)
		{
			value = (D3D12CompositionRenderer.IsSoftwareRenderingForced() ? " (software graphics: Draw with the processor is on, Settings > Advanced)" : " (software graphics: no graphics chip here runs Direct3D 12)");
		}
		else
		{
			value = "";
		}
		AppLogger.Log($"Glimbar started on {window.CompositionRenderer.AdapterName}{value}, {_islandWindows.Count} island(s)");
		AppLogger.Log("Windows: " + SystemCapabilities.DescribeEnvironment());
	}

	private void SubscribeShellEvents(IslandWindow window)
	{
		_trayIconReader.RegisterIcon(window.Overlay.Handle, "Glimbar", window.Overlay.Dpi);
		window.Overlay.TrayIconMessage += _tray.HandleTrayMouseButtonUp;
		window.Overlay.TaskbarCreated += _trayIconReader.ReRegisterIcon;
		window.Overlay.DpiChanged += _trayIconReader.UpdateDpi;
		window.Overlay.DpiChanged += _ => ScheduleDisplayRebuild();
		window.Overlay.DisplayChanged += ScheduleDisplayRebuild;
		window.Overlay.WallpaperChanged += WallpaperGlassService.InvalidateStillWallpaper;
		window.Overlay.Destroyed += () =>
		{
			RequestShutdown("the main island's window was closed (a close sent to a Glimbar window: Alt+F4 on its taskbar, Task Manager's End task, or another program)");
		};
		window.Overlay.PowerBroadcast += _power.RefreshStatus;
		window.Overlay.SessionEnded += () =>
		{
			AppLogger.Log("Glimbar ends: Windows is ending the session (sign out, restart or shut down)");
			AppLogger.Flush();
		};
		window.Overlay.SessionEnded += SurfaceSafetyGuard.ResetRollout;
		window.Overlay.SessionEnded += WallpaperSafetyGuard.ClearRecovery;
		window.Overlay.SessionEnded += CrashTrailReader.RemoveRunMarker;
		window.Overlay.SessionEnding += _taskbarGuard.RestoreForSessionEnd;
		window.Overlay.SessionEnded += _taskbarGuard.RestoreForSessionEnd;
		window.Overlay.SessionEndCanceled += _taskbarGuard.CancelSessionEnd;
		window.Overlay.SessionEnded += ReleaseTaskbarWorkArea;
		_packageChangeMonitor = new PackageChangeMonitor(autoHideEnabled =>
		{
			_taskbarGuard.RestoreForPackageChange(autoHideEnabled);
			PostToMainThread(() =>
			{
				_taskbarGuard.RestoreForPackageChange(autoHideEnabled);
				ReleaseTaskbarWorkArea();
			});
		});
	}

	private void ScheduleDisplayRebuild()
	{
		_display.DisplayRebuildPending = true;
		_display.DisplayRebuildAt = 0;
		_display.InvalidateIsland();
	}

	private void ReleaseTaskbarWorkArea()
	{
		foreach (var overlay in _taskbarLayout.GetTaskbarOverlays())
			overlay.ReleaseAppBar();
		_taskbarOverlays.WorkAreaBroker.Release();
	}

	private void StartMediaAndScheduleWarmUp()
	{
		_windowServices.Icons.WarmUpInstalledAppIconsFromKeptPins();
		_windowServices.StartMenu.AppLauncher.WarmUpCatalog();
		_hud.RunAfterDelay(_isLowEndHardware ? 15000 : 2500, () =>
		{
			AppSettings settings = _settings;
			if (settings.OwnStart)
				UiDispatcher.Post(() => _windowServices.StartMenu.Prewarm(settings));
		});
		if (_isLowEndHardware)
		{
			AppLogger.Log($"Low-end PC ({Environment.ProcessorCount} logical processors, {(double)System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0.0} GB): lighter background work");
			ScreenCaptureService.QualityScale = 0.5;
		}
		_hud.RunAfterDelay(_isLowEndHardware ? 60000 : 8000, () =>
		{
			FpsCounterPermission.StartPermissionCheck();
			StartupRegistration.QueueStateRefresh();
			WindowsStartPinsStore.WarmUp(_windowServices.Icons.PrewarmInstalledAppIcons);
			PostToMainThread(() =>
			{
				_windowServices.Settings.PreloadSettingsWindow(_settings, _createSettingsContext(), _queueSettingsEdit);
			});
			_windowServices.Settings.WindowReleased += () =>
			{
				_memory.NotifySettingsWindowReleased();
			};
		});
	}

	private void StartDeviceMonitors()
	{
		_audio.StartOutputMonitoring();
		_power.StartMonitoring();
		_displayBrightnessController.BrightnessChanged += () =>
		{
			PostToMainThread(() =>
			{
				if (_settings.ShowBrightnessHud && !_hasOpenControlsPanel())
				{
					_hud.Show(HudKind.Brightness, _islandMetrics.HudSeconds, "");
				}
			});
		};
		_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(_islandWindows[0].Monitor));
		_displayBrightnessController.Initialize();
		_connectivity.StartMonitoring();
	}

	private void StartShellIntegrations(IslandWindow window)
	{
		_audio.EnableVolumeFlyoutHidingIfConfigured();
		window.Overlay.TaskbarCreated += () =>
		{
			_audio.EnableVolumeFlyoutHidingIfConfigured();
		};
		TaskbarGuard.RestoreSavedTaskbarState("after the last run ended without doing so");
		_tray.ApplyTaskbarAutoHide();
		RunTestHang();
		RunTestSlowSound();
	}

	private void StartShelfAndClipboard(IslandWindow window)
	{
		_shelf.AttachWindow(window);
		_clipboard.AttachWindow(window);
	}

	private void SubscribeHotkeysAndWidgets(IslandWindow window)
	{
		_globalHotkeyService.AttachWindow(window.Overlay);
		window.Overlay.HotkeyPressed += _handleTaskbarHookMessage;
		_globalHotkeyService.HotkeyPressed += _handleGlobalHotkeyAction;
		_calendarSubscriptionService.CalendarChanged += _display.InvalidateIsland;
		_weatherService.WeatherChanged += _display.InvalidateIsland;
		_connectivityMonitor.PingStatsChanged += _display.InvalidateIsland;
		_websiteWidgetService.SitesChanged += () =>
		{
			_widgets.InvalidateWidgetTileCache(WidgetTiles.Website);
			_display.InvalidateIsland();
		};
		_currencyRateService.RatesChanged += () => PostToMainThread(() =>
		{
			_widgets.InvalidateWidgetTileCache(WidgetTiles.Currency);
			_display.InvalidateIsland();
		});
		SystemEvents.UserPreferenceChanged += HandleUserPreferenceChanged;
	}

	private void StartPrivacyAndSharing(IslandWindow window)
	{
		_audio.StartSessionMonitoring();
		_privacyConsentMonitor.PrivacyChanged += _display.InvalidateIsland;
		_privacyConsentMonitor.StartMonitoring();
		_privacyConsentMonitor.UpdateMicrophoneActivity(_audio.MicSnapshot.InUse, _audio.GetMicrophoneAppIds());
		_downloadFolderWatcher.RefreshRequested += _display.InvalidateIsland;
		_downloadFolderWatcher.DownloadCompleted += _showDownloadDoneHud;
		_downloadFolderWatcher.StartWatching();
		_cameraCaptureService.Changed += _display.InvalidateIsland;
		_shareSheetService.InitializeForWindow(window.Overlay.Handle);
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			islandWindow.Renderer.ShareSheetAvailable = _shareSheetService.IsAvailable;
		}
	}

	private void RunTestHang()
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_HANG") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the loop stops for 20 s in 15 s (GLIMBAR_TEST_HANG=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(delegate
		{
			PostToMainThread(() =>
			{
				AppLogger.Log("Test: the loop stops now");
				Thread.Sleep(TimeSpan.FromSeconds(20L));
				AppLogger.Log("Test: the loop runs again");
			});
		}, TaskScheduler.Default);
	}

	private void RunTestSlowSound()
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_SLOW_SOUND") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the sound thread is held for 9 s in 15 s (GLIMBAR_TEST_SLOW_SOUND=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(task =>
		{
			SoundDispatcher.Instance.Enqueue("the test hold", () =>
			{
				Thread.Sleep(TimeSpan.FromSeconds(9L));
			});
			for (int delaySeconds = 1; delaySeconds <= 9; delaySeconds++)
			{
				int second = delaySeconds;
				_ = Task.Delay(TimeSpan.FromSeconds(second)).ContinueWith(delegate
				{
					PostToMainThread(() =>
					{
						long timestamp = Stopwatch.GetTimestamp();
						_audio.PollPeakLevel();
						_audio.GetLatestMicPeakLevel();
						if (second == 1)
						{
							_audio.QueueVolumeChange(_audio.VolumeSnapshot.Level);
						}
						AppLogger.Log($"Test: the loop ran {second} s into the hold; its sound asks took {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0.0} ms");
					});
				}, TaskScheduler.Default);
			}
		}, TaskScheduler.Default);
	}

	internal void ApplyAccessibilitySettings(IslandWindow window)
	{
		window.Renderer.HighContrast = SettingValueCoercion.CoerceBool(_settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		bool reduceMotion = SettingValueCoercion.CoerceBool(_settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		window.PanelController.ReduceMotion = reduceMotion;
		window.Renderer.ReduceMotion = reduceMotion;
		window.SettlePresentation();
		LiquidMorphController.AnimationsEnabled = !reduceMotion;
		window.NeedsRedraw = true;
	}

	private void HandleUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
	{
		bool refreshLocale = e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Locale;
		PostToMainThread(() =>
		{
			if (refreshLocale)
			{
				CultureInfo.CurrentCulture.ClearCachedData();
				if (GlimbarLocalization.RefreshSystemLanguage(_settings.Language))
				{
					_refreshLanguageFonts(_settings);
					_desktopWidgets.InvalidateRenderCache();
					_windowServices.Settings.RefreshSettingsWindow();
				}
				foreach (IslandWindow item in _islandWindows)
				{
					item.PanelController.SetOverlayWidth(DisplayCoordinator.ComputeOverlayStripWidth(_settings, item));
				}
			}
			foreach (IslandWindow window in _islandWindows)
			{
				ApplyAccessibilitySettings(window);
			}
			DisplayPixelGeometry.InvalidateCache();
			_requestRedraw();
		});
	}

	public void Dispose()
	{
		_updates.Stop();
		_agents.Dispose();
		_applyPendingSettingsOnShutdown();
		_settingsStore.Dispose(); _windowServices.Dispose();
		SystemEvents.UserPreferenceChanged -= HandleUserPreferenceChanged;
		DisposeBackgroundServices();
		_controlList.Dispose();
		_connectivity.Dispose();
		_power.Dispose();
		_audio.Dispose();
		_trayIconReader.Dispose();
		_taskbarOverlays.Dispose();
		try
		{
			_wallpaper.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Live wallpaper: stop failed: " + exception.Message);
		}
		_taskbarGuard.Dispose();
		_desktopSnow.Dispose();
		_reminders.Dispose();
		_demo.Dispose();
		_hud.Dispose();
		_cameraCaptureService.Dispose();
		_downloadFolderWatcher.Dispose();
		_privacyConsentMonitor.Dispose();
		_globalHotkeyService.Dispose();
		_clipboard.Dispose();
		_shelf.Dispose();
		_calendarSubscriptionService.Dispose();
		_weatherService.Dispose();
		_connectivityMonitor.Dispose();
		_websiteWidgetService.Dispose();
		_currencyRateService.Dispose();
		_proxyCoordinator.Dispose();
		_screenTimeTracker.SaveIfDirty();
		_widgets.Dispose();
		_desktopWidgets.Dispose();
		_systemStats.Dispose();
		_memory.Dispose();
		_graphicsRecovery.Dispose();
		_notifications.Dispose();
		_displayBrightnessController.Dispose();
		SoundDispatcher.Instance.Shutdown(1000);
		_cardWarmUp.Dispose();
		_media.Dispose();
		foreach (IslandWindow window in _islandWindows)
		{
			window.Dispose();
		}
		_altTabRing.Dispose();
		_islandWindows.Clear();
	}

	private void DisposeBackgroundServices()
	{
		_capture.Dispose();
		_pinnedAppLauncher.Dispose();
		_exportFolderWatcher.Dispose();
		_cardRecorder.Dispose();
		_notifyEndpoint.Dispose();
		_priceTicker()?.Dispose();
		_phoneShare.Dispose();
	}
}
