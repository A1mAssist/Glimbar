using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Start;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Tray;
using Glimbar.App.Features.Updates;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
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
	private readonly IslandPanelState _panelState;
	private readonly IslandMetrics _islandMetrics;
	private readonly WindowServiceComposition _windowServices;
	private readonly LiquidMorphService _liquidMorph;
	private readonly DisplayCoordinator _display;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly SettingsPreferencesCoordinator _settingsPreferences;
	private readonly BackgroundServicesCoordinator _backgroundServices;
	private readonly FrameLoopCoordinator _frameLoop;
	private readonly LiveActivityCoordinator _activity;
	private readonly TaskbarInputCoordinator _taskbarInput;
	private readonly HotkeyCoordinator _hotkeys;
	private readonly bool _isLowEndHardware;

	private readonly TrayCoordinator _tray;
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
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly ControlListCoordinator _controlList;
	private readonly WallpaperCoordinator _wallpaper;
	private readonly DesktopSnowCoordinator _desktopSnow;
	private readonly RemindersCoordinator _reminders;
	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly ScreenTimeTracker _screenTimeTracker;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly GraphicsRecoveryCoordinator _graphicsRecovery;
	private readonly NotificationCoordinator _notifications;
	private readonly CardWarmUpCoordinator _cardWarmUp;
	private readonly MediaCoordinator _media;
	private readonly AltTabRingCoordinator _altTabRing;

	private string _shutdownReason = "";
	private int _sessionEnded;
	private bool _backgroundStarted;
	private BrightnessKeyHook? _brightnessKeyHook;

	internal LifecycleCoordinator(
		RuntimeSettingsStore settingsStore,
		List<IslandWindow> islandWindows,
		IslandMetrics islandMetrics,
		WindowServiceComposition windowServices,
		LiquidMorphService liquidMorph,
		DisplayCoordinator display,
		SettingsCoordinator settingsCoordinator,
		SettingsPreferencesCoordinator settingsPreferences,
		BackgroundServicesCoordinator backgroundServices,
		FrameLoopCoordinator frameLoop,
		LiveActivityCoordinator activity,
		TaskbarInputCoordinator taskbarInput,
		HotkeyCoordinator hotkeys,
		bool isLowEndHardware,
		TrayCoordinator tray,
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
		TaskbarOverlayCoordinator taskbarOverlays,
		ControlListCoordinator controlList,
		WallpaperCoordinator wallpaper,
		DesktopSnowCoordinator desktopSnow,
		RemindersCoordinator reminders,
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
		_panelState = new IslandPanelState(islandWindows);
		_islandMetrics = islandMetrics;
		_windowServices = windowServices;
		_liquidMorph = liquidMorph;
		_display = display;
		_settingsCoordinator = settingsCoordinator;
		_settingsPreferences = settingsPreferences;
		_backgroundServices = backgroundServices;
		_frameLoop = frameLoop;
		_activity = activity;
		_taskbarInput = taskbarInput;
		_hotkeys = hotkeys;
		_isLowEndHardware = isLowEndHardware;
		_tray = tray;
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
		_taskbarOverlays = taskbarOverlays;
		_controlList = controlList;
		_wallpaper = wallpaper;
		_desktopSnow = desktopSnow;
		_reminders = reminders;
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

	internal bool SessionEnded => Volatile.Read(ref _sessionEnded) != 0;

	internal void ConfigureDemo(string? demoMode) => _demo.Mode = demoMode;

	internal void RequestShutdown(string text)
	{
		Interlocked.CompareExchange(ref _shutdownReason, text, "");
		_windowServices.Settings.SkipSettingsPreload = true;
		_frameLoop.Stop();
	}

	internal void PostToMainThread(Action action)
	{
		_frameLoop.Post(action);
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
		if (_isLowEndHardware)
		{
			AppLogger.Log($"Low-end PC ({Environment.ProcessorCount} logical processors, {(double)System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0.0} GB): lighter background work");
			ScreenCaptureService.QualityScale = 0.5;
		}
		StartDeviceMonitors();
		StartupProfiler.RecordCheckpoint("device monitoring scheduled");
		StartShellIntegrations(window);
		StartupProfiler.RecordCheckpoint("shell recovery and tray");
		StartShelfAndClipboard(window);
		SubscribeHotkeysAndWidgets(window);
		SubscribeActivityEvents();
		_backgroundServices.WireBackgroundServices();
		StartupProfiler.RecordCheckpoint("background services wired");
		_settingsPreferences.ApplySettings(_settings, null);
		StartupProfiler.RecordCheckpoint("settings applied");
		StartupRegistration.RepairStartupPath();
		if (OpenSettingsOnStartup)
		{
			_settingsCoordinator.OpenSettingsWindow();
		}
		_onboarding.InitializeFirstRun();
		_settingsCoordinator.WarnUnsafeSurface();
		_settingsCoordinator.WarnUnsafeWallpaper();
		_demo.Run();
		StartupProfiler.FlushCheckpoints();
		_frameLoop.Run(StartDeferredServices);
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
		_tray.BindWindow(window);
		window.Overlay.DisplayChanged += _display.ScheduleDisplayRebuild;
		window.Overlay.WallpaperChanged += WallpaperGlassService.InvalidateStillWallpaper;
		window.Overlay.Destroyed += () =>
		{
			RequestShutdown("the main island's window was closed (a close sent to a Glimbar window: Alt+F4 on its taskbar, Task Manager's End task, or another program)");
		};
		window.Overlay.PowerBroadcast += _power.RefreshStatus;
		window.Overlay.SessionEnded += () =>
		{
			Interlocked.Exchange(ref _sessionEnded, 1);
			uint flags = window.Overlay.SessionEndFlags;
			string reason = WindowsSessionEnd.IsServicingClose(flags)
				? "Windows is closing Glimbar for servicing (ENDSESSION_CLOSEAPP)"
				: "Windows is ending the session (sign out, restart or shut down)";
			AppLogger.Log($"Glimbar ends: {reason} (flags=0x{flags:X8})");
			AppLogger.Flush();
			RequestShutdown(reason);
		};
		window.Overlay.SessionEnded += SurfaceSafetyGuard.ResetRollout;
		window.Overlay.SessionEnded += WallpaperSafetyGuard.ClearRecovery;
		window.Overlay.SessionEnded += CrashTrailReader.RemoveRunMarker;
		_tray.BindSessionRecovery(window);
	}

	private void StartDeferredServices()
	{
		StartupProfiler.RecordMilestoneOnce("starting background services after the first pass");
		_backgroundStarted = true;
		ApplyBackgroundSettings(_settings, null);
		_windowServices.StartMenu.AppLauncher.WarmUpCatalog();
		_windowServices.Icons.WarmUpInstalledAppIconsFromKeptPins();
		// Shell links can live on redirected drives. Keep COM on an STA, off both UI threads.
		var shortcuts = new Thread(() =>
		{
			try
			{
				ShortcutCreator.UpdateExistingShortcutAppIds();
				StartupProfiler.RecordMilestoneOnce("shortcuts");
			}
			catch (Exception error) { AppLogger.Log("Shortcut repair: " + error.Message); }
		})
		{
			IsBackground = true, Name = "Glimbar shortcut repair", Priority = ThreadPriority.BelowNormal
		};
		shortcuts.SetApartmentState(ApartmentState.STA);
		shortcuts.Start();
		_updates.Start();
		_shareSheetService.InitializeForWindow(_islandWindows[0].Overlay.Handle);
		foreach (IslandWindow window in _islandWindows)
			window.Renderer.ShareSheetAvailable = _shareSheetService.IsAvailable;
		_hud.RunAfterDelay(_isLowEndHardware ? 15000 : 2500, () =>
		{
			AppSettings settings = _settings;
			if (settings.OwnStart)
				UiDispatcher.Post(() => _windowServices.StartMenu.Prewarm(settings));
		});
		_hud.RunAfterDelay(_isLowEndHardware ? 60000 : 8000, () =>
		{
			FpsCounterPermission.StartPermissionCheck();
			StartupRegistration.QueueStateRefresh();
			WindowsStartPinsStore.WarmUp(_windowServices.Icons.PrewarmInstalledAppIcons);
			PostToMainThread(() =>
			{
				_windowServices.Settings.PreloadSettingsWindow(_settings,
					_settingsCoordinator.CreateSettingsContext(), _settingsCoordinator.QueueSettingsEdit);
			});
		});
	}

	internal void ApplyBackgroundSettings(AppSettings settings, AppSettings? previous)
	{
		if (!_backgroundStarted) return;
		_activity.ApplyMonitoringSettings(settings, previous);
		if (ShouldSyncDesktopWidgets(settings, previous))
			_desktopWidgets.Restore();
	}

	internal static bool ShouldSyncDesktopWidgets(AppSettings settings, AppSettings? previous) =>
		previous is null ? settings.DesktopWidgets.Count != 0 :
		settings.DesktopWidgets != previous.DesktopWidgets || settings.ClockStyle != previous.ClockStyle ||
		settings.DayClockSize != previous.DayClockSize;

	private void StartDeviceMonitors()
	{
		_audio.StartOutputMonitoring();
		_power.StartMonitoring();
		_power.Resumed += OnDevicesResumed;
		_displayBrightnessController.BrightnessChanged += () =>
		{
			PostToMainThread(() =>
			{
				if (_settings.ShowBrightnessHud && !_panelState.HasOpenControlsPanel())
				{
					_hud.Show(HudKind.Brightness, _islandMetrics.HudSeconds, "");
				}
			});
		};
		_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(_islandWindows[0].Monitor));
		_displayBrightnessController.BeginInitialize(_frameLoop.Redraw.Request);
		_brightnessKeyHook = new BrightnessKeyHook(OnBrightnessKey);
		_connectivity.StartMonitoring();
	}

	private void OnDevicesResumed() => PostToMainThread(() =>
	{
		_display.ScheduleResume();
		_audio.ResumeMonitoring();
		_connectivity.ResumeMonitoring();
	});

	private void OnBrightnessKey(bool increase) =>
		PostToMainThread(() =>
		{
			if (!_displayBrightnessController.HandleBrightnessKey(increase))
				return;
			if (_settings.ShowBrightnessHud && !_panelState.HasOpenControlsPanel())
				_hud.Show(HudKind.Brightness, _islandMetrics.HudSeconds, "");
			else
				_display.InvalidateIsland();
		});

	private void StartShellIntegrations(IslandWindow window)
	{
		_audio.EnableVolumeFlyoutHidingIfConfigured();
		window.Overlay.TaskbarCreated += () =>
		{
			_audio.EnableVolumeFlyoutHidingIfConfigured();
		};
		TaskbarGuard.RestoreSavedTaskbarState("after the last run ended without doing so");
		_tray.ApplyTaskbarAutoHide();
		LifecycleTestHooks.Arm(PostToMainThread, _audio);
	}

	private void StartShelfAndClipboard(IslandWindow window)
	{
		_shelf.AttachWindow(window);
		_clipboard.AttachWindow(window);
	}

	private void SubscribeHotkeysAndWidgets(IslandWindow window)
	{
		_globalHotkeyService.AttachWindow(window.Overlay);
		_taskbarInput.AttachWindow(window);
		_globalHotkeyService.HotkeyPressed += _hotkeys.HandleGlobalHotkeyAction;
		_windowServices.Settings.WindowReleased += _memory.NotifySettingsWindowReleased;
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

	private void SubscribeActivityEvents()
	{
		_audio.StartSessionMonitoring();
		_privacyConsentMonitor.PrivacyChanged += _display.InvalidateIsland;
		_privacyConsentMonitor.UpdateMicrophoneActivity(_audio.MicSnapshot.InUse, _audio.GetMicrophoneAppIds());
		_downloadFolderWatcher.RefreshRequested += _display.InvalidateIsland;
		_downloadFolderWatcher.DownloadCompleted += _activity.ShowDownloadDoneHud;
		_cameraCaptureService.Changed += _display.InvalidateIsland;
	}

	internal void ApplyAccessibilitySettings(IslandWindow window)
	{
		window.Renderer.HighContrast = SettingValueCoercion.CoerceBool(_settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		bool reduceMotion = SettingValueCoercion.CoerceBool(_settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		window.PanelController.ReduceMotion = reduceMotion;
		window.Renderer.ReduceMotion = reduceMotion;
		window.SettlePresentation();
		_liquidMorph.AnimationsEnabled = !reduceMotion;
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
					_settingsPreferences.RefreshLanguageFonts(_settings);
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
			_frameLoop.Redraw.Request();
		});
	}

	public void Dispose()
	{
		_updates.Stop();
		_agents.Dispose();
		_settingsPreferences.ApplyPendingSettings(shuttingDown: true);
		_windowServices.Settings.WindowReleased -= _memory.NotifySettingsWindowReleased;
		_settingsStore.Dispose(); _windowServices.Dispose();
		SystemEvents.UserPreferenceChanged -= HandleUserPreferenceChanged;
		_backgroundServices.Dispose();
		_power.Resumed -= OnDevicesResumed;
		_controlList.Dispose();
		_connectivity.Dispose();
		_power.Dispose();
		_audio.Dispose();
		_brightnessKeyHook?.Dispose();
		_brightnessKeyHook = null;
		_tray.DisposeTrayIconReader();
		_taskbarOverlays.Dispose();
		_taskbarInput.DisableTaskbarNumberKeyboardHook();
		try
		{
			_wallpaper.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Live wallpaper: stop failed: " + exception.Message);
		}
		_tray.DisposeTaskbarGuard();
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
		_liquidMorph.Dispose();
		_islandWindows.Clear();
	}

}
