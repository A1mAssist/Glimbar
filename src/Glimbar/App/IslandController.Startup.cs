using System;
using System.Threading;
using Glimbar.Windowing;
using Microsoft.Win32;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Platform.Windows;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void RequestShutdown(string text)
	{
		Interlocked.CompareExchange(ref _shutdownReason, text, "");
		WindowServices.Settings.SkipSettingsPreload = true;
		_renderLoopRunning = false;
	}

	internal void ConfigureDemo(string? demoMode) => _demo.Mode = demoMode;

	private IslandWindow IslandWindow => _islandWindows[0];

	public int Run()
	{
		StartupProfiler.RecordCheckpoint("Run");
		CreateIslandWindows();
		StartupProfiler.RecordCheckpoint("islands built");
		StartupProfiler.FlushCheckpoints();

		var window = IslandWindow;
		LogDisplayAdapter(window);
		SubscribeShellEvents(window);
		StartMediaAndScheduleWarmUp();
		StartDeviceMonitors();
		StartShellIntegrations(window);
		StartShelfAndClipboard(window);
		SubscribeHotkeysAndWidgets(window);
		StartPrivacyAndSharing(window);
		WireBackgroundServices();
		_cardRecorder.Subscribe();
		ApplySettings(_settings, null);
		StartupRegistration.RepairStartupPath();
		if (OpenSettingsOnStartup)
		{
			OpenSettingsWindow();
		}
		_onboarding.InitializeFirstRun();
		WarnUnsafeSurface();
		WarnUnsafeWallpaper();
		_demo.Run();
		_updates.Start();
		RunRenderLoop();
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
		_displayRebuildPending = true;
		_displayRebuildAt = 0;
		InvalidateIsland();
	}

	private void ReleaseTaskbarWorkArea()
	{
		foreach (var overlay in GetTaskbarOverlays())
			overlay.ReleaseAppBar();
		_taskbarWorkAreaBroker.Release();
	}

	private void StartMediaAndScheduleWarmUp()
	{
		WindowServices.Icons.WarmUpInstalledAppIconsFromKeptPins();
		WindowServices.StartMenu.AppLauncher.WarmUpCatalog();
		_hud.RunAfterDelay(IsLowEndHardware ? 15000 : 2500, () =>
		{
			AppSettings settings = _settings;
			if (settings.OwnStart)
				UiDispatcher.Post(() => WindowServices.StartMenu.Prewarm(settings));
		});
		if (IsLowEndHardware)
		{
			AppLogger.Log($"Low-end PC ({Environment.ProcessorCount} logical processors, {(double)System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0.0} GB): lighter background work");
			ScreenCaptureService.QualityScale = 0.5;
		}
		_hud.RunAfterDelay(IsLowEndHardware ? 60000 : 8000, () =>
		{
			FpsCounterPermission.StartPermissionCheck();
			StartupRegistration.QueueStateRefresh();
			WindowsStartPinsStore.WarmUp(WindowServices.Icons.PrewarmInstalledAppIcons);
			PostToMainThread(() =>
			{
				WindowServices.Settings.PreloadSettingsWindow(_settings, CreateSettingsContext(), QueueSettingsEdit);
			});
			WindowServices.Settings.WindowReleased += () =>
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
				if (_settings.ShowBrightnessHud && !HasOpenControlsPanel())
				{
					_hud.Show(HudKind.Brightness, _islandMetrics.HudSeconds, "");
				}
			});
		};
		_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(IslandWindow.Monitor));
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
		window.Overlay.HotkeyPressed += HandleTaskbarHookMessage;
		_globalHotkeyService.HotkeyPressed += HandleGlobalHotkeyAction;
		_calendarSubscriptionService.CalendarChanged += InvalidateIsland;
		_weatherService.WeatherChanged += InvalidateIsland;
		_connectivityMonitor.PingStatsChanged += InvalidateIsland;
		_websiteWidgetService.SitesChanged += () =>
		{
			_widgets.InvalidateWidgetTileCache(WidgetTiles.Website);
			InvalidateIsland();
		};
		_currencyRateService.RatesChanged += () => PostToMainThread(() =>
		{
			_widgets.InvalidateWidgetTileCache(WidgetTiles.Currency);
			InvalidateIsland();
		});
		SystemEvents.UserPreferenceChanged += HandleUserPreferenceChanged;
	}

	private void StartPrivacyAndSharing(IslandWindow window)
	{
		_audio.StartSessionMonitoring();
		_privacyConsentMonitor.PrivacyChanged += InvalidateIsland;
		_privacyConsentMonitor.StartMonitoring();
		_privacyConsentMonitor.UpdateMicrophoneActivity(_audio.MicSnapshot.InUse, _audio.GetMicrophoneAppIds());
		_downloadFolderWatcher.RefreshRequested += InvalidateIsland;
		_downloadFolderWatcher.DownloadCompleted += ShowDownloadDoneHud;
		_downloadFolderWatcher.StartWatching();
		_cameraCaptureService.Changed += InvalidateIsland;
		_shareSheetService.InitializeForWindow(window.Overlay.Handle);
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			islandWindow.Renderer.ShareSheetAvailable = _shareSheetService.IsAvailable;
		}
	}
}
