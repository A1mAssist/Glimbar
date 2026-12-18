using System;
using System.Threading;
using Microsoft.Win32;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public void Dispose()
	{
		_updates.Stop();
		_agents.Dispose();
		ApplyPendingSettings(shuttingDown: true);
		_settingsStore.Dispose(); WindowServices.Dispose();
		SystemEvents.UserPreferenceChanged -= HandleUserPreferenceChanged;
		DisposeBackgroundServices();
		_controlList.Dispose();
		_connectivity.Dispose();
		_power.Dispose();
		_audio.Dispose();
		_trayIconReader.Dispose();
		TeardownTaskbarOverlays(false);
		DisposeRetiredShellHost();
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
		ReleaseWarmUpSessions();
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
		_priceTicker?.Dispose();
		_phoneShare.Dispose();
	}
}
