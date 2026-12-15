using System;
using System.Threading;
using Microsoft.Win32;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public void Dispose()
	{
		ApplyPendingSettings(shuttingDown: true);
		_settingsSaves.Dispose();
		SystemEvents.UserPreferenceChanged -= HandleUserPreferenceChanged;
		DisposeBackgroundServices();
		_trayIconReader.Dispose();
		_volumeFlyoutHider.Dispose();
		TeardownTaskbarOverlays(false);
		DisposeRetiredShellHost();
		try
		{
			StopWallpaperSignalWindow();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Live wallpaper: stop failed: " + exception.Message);
		}
		_taskbarGuard.Dispose();
		try
		{
			_snowSimulation.Dispose();
		}
		catch (Exception snowError)
		{
			AppLogger.Log("Desktop snow: " + snowError.Message);
		}
		_reminderTimer?.Dispose();
		lock (_hudTimers)
		{
			foreach (Timer item in _hudTimers)
			{
				item.Dispose();
			}
		}
		_cameraCaptureService.Dispose();
		_downloadFolderWatcher.Dispose();
		_privacyConsentMonitor.Dispose();
		_audioSessionMonitor.Dispose();
		_bluetoothRadioController.Dispose();
		_wifiRadioController.Dispose();
		_wifiService.Dispose();
		_bluetoothAudioRouter.Dispose();
		_fpsCounterPermission.Dispose();
		_globalHotkeyService.Dispose();
		_clipboardHistoryStore.Dispose();
		_shelfService.Dispose();
		_calendarSubscriptionService.Dispose();
		_weatherService.Dispose();
		_connectivityMonitor.Dispose();
		_websiteWidgetService.Dispose();
		_currencyRateService.Dispose();
		_screenTimeTracker.SaveIfDirty();
		DisposeWidgetServices();
		_lyricsService.Dispose();
		_lyricsDrawer?.Dispose();
		_systemStatsReader.Dispose();
		_deckServer?.Dispose();
		_notificationListenerService.Dispose();
		CurrentHudNotification?.Icon?.Dispose();
		_bluetoothDeviceService.Dispose();
		_controllerBatteryService.Dispose();
		_displayBrightnessController.Dispose();
		_powerStatusMonitor.Dispose();
		_audioOutputService.Dispose();
		SoundDispatcher.Instance.Shutdown(1000);
		_mediaSession.Dispose();
		_musicSessionMonitor.Dispose();
		_shelfThumbnailCache.Dispose();
		ReleaseWarmUpSessions();
		_mediaArtwork?.Dispose();
		foreach (IslandWindow window in _islandWindows)
		{
			window.Dispose();
		}
		_islandWindows.Clear();
	}

	private void DisposeBackgroundServices()
	{
		_browserChromeController.Stop();
		_pinnedWebTileCache.Dispose();
		_microphoneTest.Dispose();
		_screenRecorder.Dispose();
		_pinnedAppLauncher.Dispose();
		_captureLibraryWatcher.Dispose();
		_exportFolderWatcher.Dispose();
		_obsClient.Dispose();
		DisposeCardRecorder();
		_notifyEndpoint.Dispose();
		_priceTicker?.Dispose();
		_phoneShareServer.Dispose();
		DisposeChat();
		_phoneDrawer?.Dispose();
	}
}
