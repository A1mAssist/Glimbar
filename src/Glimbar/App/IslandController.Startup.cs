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
		IslandWindowHost.SkipSettingsPreload = true;
		_renderLoopRunning = false;
	}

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
		SubscribeRecorderCallback();
		ApplySettings(_settings, null);
		StartupRegistration.RepairStartupPath();
		if (OpenSettingsOnStartup)
		{
			OpenSettingsWindow();
		}
		InitializeFirstRunSettings();
		WarnUnsafeSurface();
		WarnUnsafeWallpaper();
		RunDemoScenario();
		StartAutomaticUpdateCheck();
		RunRenderLoop();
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
		window.Overlay.TrayIconMessage += HandleTrayMouseButtonUp;
		window.Overlay.TaskbarCreated += _trayIconReader.ReRegisterIcon;
		window.Overlay.DpiChanged += _trayIconReader.UpdateDpi;
		window.Overlay.DpiChanged += _ => ScheduleDisplayRebuild();
		window.Overlay.DisplayChanged += ScheduleDisplayRebuild;
		window.Overlay.WallpaperChanged += WallpaperGlassService.InvalidateStillWallpaper;
		window.Overlay.Destroyed += () =>
		{
			RequestShutdown("the main island's window was closed (a close sent to a Glimbar window: Alt+F4 on its taskbar, Task Manager's End task, or another program)");
		};
		window.Overlay.PowerBroadcast += _powerStatusMonitor.RefreshStatus;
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
		_mediaSession.SnapshotChanged += InvalidateIsland;
		_ = _mediaSession.InitializeAsync();
		IslandWindowHost.WarmUpInstalledAppIconsFromKeptPins();
		IslandWindowHost.AppLauncherPanel.WarmUpCatalog();
		RunAfterDelay(IsLowEndHardware ? 15000 : 2500, () =>
		{
			AppSettings settings = _settings;
			if (settings.OwnStart)
				UiDispatcher.Post(() => IslandWindowHost.PrewarmStartMenu(settings));
		});
		if (IsLowEndHardware)
		{
			AppLogger.Log($"Low-end PC ({Environment.ProcessorCount} logical processors, {(double)System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0.0} GB): lighter background work");
			ScreenCaptureService.QualityScale = 0.5;
		}
		RunAfterDelay(IsLowEndHardware ? 60000 : 8000, () =>
		{
			FpsCounterPermission.StartPermissionCheck();
			StartupRegistration.QueueStateRefresh();
			WindowsStartPinsStore.WarmUp(IslandWindowHost.PrewarmInstalledAppIcons);
			PostToMainThread(() =>
			{
				IslandWindowHost.PreloadSettingsWindow(_settings, CreateSettingsContext(), QueueSettingsEdit);
			});
			IslandWindowHost.WindowReleased += () =>
			{
				_loggedCleanupDeferral = false;
				_settingsCleanupPending = true;
				if (TraceRenderLoop)
				{
					AppLogger.Log("Memory: Settings let go; a sweep at the next quiet moment");
				}
				InvalidateIsland();
			};
		});
	}

	private void StartDeviceMonitors()
	{
		_audioOutputService.VolumePopupRequested += () =>
		{
			PostToMainThread(ShowVolumeHud);
		};
		_audioOutputService.ReadoutChanged += InvalidateIsland;
		_audioOutputService.DefaultDeviceChanged += () =>
		{
			_defaultAudioDeviceChanged = true;
			_nextAudioRefreshAt = 0.0;
			InvalidateIsland();
		};
		_audioOutputService.StartMonitoring();
		_powerStatusMonitor.PowerChanged += HandlePowerEvent;
		_displayBrightnessController.BrightnessChanged += () =>
		{
			PostToMainThread(() =>
			{
				if (_settings.ShowBrightnessHud && !HasOpenControlsPanel())
				{
					ShowHud(HudKind.Brightness, _islandMetrics.HudSeconds, "");
				}
			});
		};
		_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(IslandWindow.Monitor));
		_displayBrightnessController.Initialize();
		_bluetoothDeviceService.DeviceChanged += (BluetoothEvent bluetoothEvent, BluetoothDeviceInfo bluetoothDevice) =>
		{
			PostToMainThread(() =>
			{
				HandleBluetoothEvent(bluetoothEvent, bluetoothDevice);
			});
		};
		_bluetoothDeviceService.StartMonitoring();
		_controllerBatteryService.DevicesChanged += InvalidateIsland;
		_controllerBatteryService.StartMonitoring();
		_bluetoothRadioController.RadioStateChanged += InvalidateIsland;
		_bluetoothRadioController.StartMonitoring();
		_wifiRadioController.RadioStateChanged += InvalidateIsland;
		_wifiRadioController.StartMonitoring();
		SubscribeControlServices();
	}

	private void StartShellIntegrations(IslandWindow window)
	{
		_notificationListenerService.MirrorNotifications = _settings.MirrorNotifications;
		_notificationListenerService.NotificationReceived += HandleNotification;
		_ = _notificationListenerService.StartAsync();
		if (_settings.ReplaceVolumeFlyout)
		{
			_volumeFlyoutHider.TryEnableHiding();
		}
		window.Overlay.TaskbarCreated += () =>
		{
			if (_settings.ReplaceVolumeFlyout)
			{
				_volumeFlyoutHider.TryEnableHiding();
			}
		};
		TaskbarGuard.RestoreSavedTaskbarState("after the last run ended without doing so");
		ApplyTaskbarAutoHide();
		RunTestHang();
		RunTestSlowSound();
		_musicSessionMonitor.SaveTestSourceIconIfRequested();
	}

	private void StartShelfAndClipboard(IslandWindow window)
	{
		_shelfService.AttachDropTarget(window.Overlay.Handle);
		_shelfService.ItemsChanged += InvalidateIsland;
		_shelfService.ItemsChanged += () =>
		{
			_shelfSelection = _shelfSelection.Retain(GetShelfPaths());
		};
		_shelfService.DragOverChanged += HandleShelfChanged;
		_shelfService.ItemsAdded += HandleShelfItemsAdded;
		_clipboardHistoryStore.SetCaptureEnabled(_settings.ClipboardEnabled);
		_clipboardHistoryStore.AttachWindow(window.Overlay, PostToMainThread);
		_clipboardHistoryStore.HistoryChanged += InvalidateIsland;
		_clipboardHistoryStore.HistoryChanged += RefreshPhoneClipboard;
		_clipboardHistoryStore.ItemCopied += () =>
		{
			_clipboardScroll = 0f;
		};
		_clipboardHistoryStore.ItemCopied += HandleClipboardCopied;
		_clipboardHistoryStore.RetentionPeriod = TimeSpan.FromHours(Math.Clamp(_settings.ClipboardKeepHours, 1, 720));
		_clipboardHistoryStore.HistorySize = Math.Clamp(_settings.ClipboardHistorySize, 3, 50);
		_clipboardHistoryStore.Load();
		_noticeQueue.NoticeEnqueued += () => _noticeScrollOffset = 0f;
		_noticeQueue.Changed += InvalidateIsland;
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
			InvalidateWidgetTileCache(WidgetTiles.Website);
			InvalidateIsland();
		};
		_currencyRateService.RatesChanged += () => PostToMainThread(() =>
		{
			InvalidateWidgetTileCache(WidgetTiles.Currency);
			InvalidateIsland();
		});
		_lyricsService.LyricsChanged += InvalidateIsland;
		SystemEvents.UserPreferenceChanged += HandleUserPreferenceChanged;
	}

	private void StartPrivacyAndSharing(IslandWindow window)
	{
		_audioSessionMonitor.SnapshotChanged += () =>
		{
			PostToMainThread(HandleMicMuteChanged);
		};
		_audioSessionMonitor.DevicesChanged += () =>
		{
			_audioDevicesChanged = true;
			InvalidateIsland();
		};
		_audioSessionMonitor.RefreshRequested += () =>
		{
			_audioRefreshRequested = true;
			InvalidateIsland();
		};
		_audioSessionMonitor.MuteMemoryChanged += memory =>
		{
			_pendingSettingsUpdates.Enqueue(settings => settings with
			{
				MicSwitchMuted = memory.Muted,
				MicSwitchIds = memory.Ids
			});
			InvalidateIsland();
		};
		_audioSessionMonitor.Start(new MicMuteMemory(_settings.MicSwitchMuted, _settings.MicSwitchIds));
		_privacyConsentMonitor.PrivacyChanged += InvalidateIsland;
		_privacyConsentMonitor.StartMonitoring();
		_privacyConsentMonitor.UpdateMicrophoneActivity(_audioSessionMonitor.MicSnapshot.InUse, _audioSessionMonitor.GetMicrophoneAppIds());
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
