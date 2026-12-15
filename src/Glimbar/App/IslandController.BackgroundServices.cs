using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Core.Formatting;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void WireBackgroundServices()
	{
		_exportFolderWatcher.RefreshRequested += InvalidateIsland;
		_exportFolderWatcher.ExportCompleted += (ExportDone export) =>
		{
			ShowNotification(GlimbarLocalization.Translate("Export done"), GlimbarLocalization.TranslateFormat("{0}, {1} in {2}", export.Name, PartialFileMonitor.FormatBytes(export.Bytes), GrowingFileMonitor.FormatDuration(export.Seconds)), null, 0f, NoticeGlyph.Media);
		};
		_shelfService.ItemsAdded += HandleMediaShelfItem;
		_shelfService.ItemsSkipped += (int itemCount) =>
		{
			ShowNotification(GlimbarLocalization.TranslateFormat("The shelf holds {0} files", 12), (itemCount == 1) ? GlimbarLocalization.Translate("1 file was left out.") : GlimbarLocalization.TranslateFormat("{0} files were left out.", itemCount), null, 0f, NoticeGlyph.Warning);
		};
		_screenRecorder.RecordingStateChanged += InvalidateIsland;
		StartCaptureLibraryWatchers();
		_screenRecorder.AudioWarning += (string recordingError) =>
		{
			ShowNotification(GlimbarLocalization.Translate("Recording"), recordingError, null, 0f, NoticeGlyph.Warning);
		};
		_screenRecorder.RecordingCompleted += (string recordingPath, string? error) =>
		{
			if (error != null)
			{
				ShowNotification(GlimbarLocalization.Translate("Recording failed"), error, null, 0f, NoticeGlyph.Warning);
			}
			else
			{
				_pendingCaptureNotices.Enqueue((recordingPath, GlimbarLocalization.Translate("Recording"), "Videos\\Glimbar"));
				InvalidateIsland();
			}
		};
		_obsClient.StateChanged += InvalidateIsland;
		_notifyEndpoint.NotificationRequested += HandleNotifyRequest;
		_notifyEndpoint.AgentHookReceived += HandleAgentHook;
		_notifyEndpoint.CustomAgentHookReceived += HandleNamedAgentHook;
		_notifyEndpoint.IsCustomAgentConfigured = (string agentName) => AgentNotifier.FindName(_settings.CustomAgents, agentName) != null;
		_notifyEndpoint.TileReceived += HandleTilePayload;
		_notifyEndpoint.ShelfPathReceived += (string droppedFilePath) =>
		{
			_droppedFiles.Enqueue(droppedFilePath);
			InvalidateIsland();
		};
		_notifyEndpoint.WebsiteOpenRequested += (string sharedUrl) =>
		{
			_sharedUrls.Enqueue(sharedUrl);
			InvalidateIsland();
		};
		_phoneShareServer.StatusChanged += InvalidateIsland;
		_phoneShareServer.FileReceived += (string phoneFilePath) =>
		{
			_incomingPhoneFiles.Enqueue(phoneFilePath);
			InvalidateIsland();
		};
		_phoneShareServer.TextReceived += (string clipboardText) =>
		{
			_incomingClipboardTexts.Enqueue(clipboardText);
			InvalidateIsland();
		};
		_shelfService.ItemsChanged += () =>
		{
			_shelfItemsSnapshot = _shelfService.Items.ToArray();
		};
	}

	private void ConfigurePriceTicker(string expression)
	{
		if (string.IsNullOrWhiteSpace(expression))
		{
			_priceTicker?.Dispose();
			_priceTicker = null;
		}
		else
		{
			if (_priceTicker is null)
			{
				_priceTicker = new PriceTicker();
				_priceTicker.QuotesChanged += InvalidateIsland;
				_priceTicker.AlertTriggered += symbol => ShowNotification(GlimbarLocalization.Translate("Price alert"), symbol, null, 0f, NoticeGlyph.Chart);
				_priceTicker.SetWidgetPanelVisible(IsWidgetPanelVisible());
			}
			_priceTicker.ConfigureSymbolsAndAlerts(expression);
		}
		bool visible = _priceTicker?.HasSymbols() == true;
		ForEachCardPanel(panel => panel.SetTickerStripVisible(visible));
	}

	private void HandleTilePayload(TilePayload payload)
	{
		lock (_tileBoardLock)
		{
			_tileBoard = _tileBoard.Upsert(payload, DateTimeOffset.Now);
		}
		if (payload.Notify && !payload.Remove)
		{
			string message = payload.Detail.Length > 0 ? $"{payload.Value}, {payload.Detail}" : payload.Value;
			var notification = new NotificationItem(0u, GlimbarLocalization.Translate("Script"), "", payload.Title,
				message, null, NoticeGlyph.None, null, "", "");
			_noticeQueue.Enqueue(notification);
			EnqueueHudNotice(notification, null);
			ShowHud(HudKind.Notification, 5f, "");
		}
		InvalidateIsland();
	}

	private void TickSystemServices(double nowSeconds)
	{
		TickCardRecorder(nowSeconds);
		SyncVolumeKeyHook();
		_audioOutputService.QueueDeviceScanIfDue(nowSeconds, IsVolumeHudActive(nowSeconds));
		UpdatePerformanceBudget();
		DetectOverlayModules(nowSeconds);
		TickLiveWallpaper(nowSeconds);
		WarnCreativeAppNightLight(nowSeconds);
		TickChatOverlay(nowSeconds);
		TickDeviceControls(nowSeconds);
		TickScriptTiles(nowSeconds);
		DrainIncomingItems();
		TickPhoneShare(nowSeconds);
		if (_deckServer is not null) TickDeckState();
	}

	private void TickDeviceControls(double nowSeconds)
	{
		bool callOpen = IsCardPanelExpanded(CardPanel.Call);
		if (_microphoneTest.IsRunning() && (!callOpen || nowSeconds >= _micTestUntil))
			_microphoneTest.Stop();
		if (callOpen && (_audioSessionMonitor.GetLatestPeakLevel() > 0.003f || _audioOutputService.PollPeakLevel() > 0.003f))
			_redraw.Request();

		bool controlsOpen = HasOpenControlsPanel();
		if (_devicePickerState.Kind != DevicePickerKind.None && !IsCardPanelVisible(_devicePickerCardPanel))
			_devicePickerState = DevicePickerState.Empty;
		TickControlList(nowSeconds, controlsOpen);
		if (nowSeconds >= _nextClipboardPruneAt)
		{
			_nextClipboardPruneAt = nowSeconds + 60;
			_clipboardHistoryStore.PruneHistory();
		}
		if ((callOpen || (controlsOpen && ControlTileLayout.HasAudioDeviceSelector(BuildControlTiles()))) && nowSeconds >= _nextAudioRefreshAt)
		{
			_nextAudioRefreshAt = nowSeconds + 5;
			RefreshAudioOutputs();
		}
		if (controlsOpen)
		{
			var window = _islandWindows.FirstOrDefault(IsControlsPanelOpen);
			if (window != null && window != _brightnessDragWindow)
			{
				_brightnessDragWindow = window;
				_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(window.Monitor));
			}
			if (nowSeconds >= _nextBrightnessRefreshAt)
			{
				_nextBrightnessRefreshAt = nowSeconds + 3;
				_displayBrightnessController.RefreshBrightnessIfDue();
			}
		}
		if (nowSeconds >= _nextControlRefreshAt && (HasOpenControlsPanel() || _nextControlRefreshAt == 0))
		{
			_nextControlRefreshAt = nowSeconds + 1;
			RefreshQuickSettingsState();
		}
	}

	private void RefreshQuickSettingsState()
	{
		bool nightLightAvailable = NightLightService.IsAvailable();
		bool nightLightEnabled = nightLightAvailable && NightLightService.IsEnabled();
		int? strength = nightLightAvailable ? NightLightService.GetStrength() : null;
		bool focusAvailable = FocusAssistController.IsFocusAssistAvailable();
		bool focusEnabled = focusAvailable && FocusAssistController.IsFocusAssistEnabled();
		string powerMode = PowerModeService.GetActiveModeName() ?? "";
		bool changed = powerMode != _powerModeText || strength != _nightLightStrength
			|| nightLightAvailable != _nightLightAvailable || nightLightEnabled != _nightLightEnabled
			|| focusAvailable != _focusAssistAvailable || focusEnabled != _controlsFocusAssist;
		_powerModeText = powerMode;
		_nightLightStrength = strength;
		_nightLightAvailable = nightLightAvailable;
		_nightLightEnabled = nightLightEnabled;
		_focusAssistAvailable = focusAvailable;
		_controlsFocusAssist = focusEnabled;
		if (changed) InvalidateIsland();
	}

	private void TickScriptTiles(double nowSeconds)
	{
		if (nowSeconds >= _nextTileExpiryAt)
		{
			_nextTileExpiryAt = nowSeconds + 1;
			lock (_tileBoardLock)
				if (_tileBoard.Count != 0) _tileBoard = _tileBoard.RemoveExpired(DateTimeOffset.Now);
		}
		bool hasTiles = _tileBoard.Count > 0;
		foreach (var window in _islandWindows)
			window.PanelController.SetTilesEnabled(hasTiles);
	}

	private void DrainIncomingItems()
	{
		while (_incomingPhoneFiles.TryDequeue(out var path))
		{
			AddIncomingShelfFile(path);
			ShowNotification(GlimbarLocalization.Translate("From your phone"),
				GlimbarLocalization.TranslateFormat("{0} is on the shelf", Path.GetFileName(path)), null, 0f, NoticeGlyph.Phone);
		}
		while (_pendingCaptureNotices.TryDequeue(out var notice))
			ShowCaptureSavedNotice(notice.Path, notice.Kind, notice.Folder);
		while (_sharedUrls.TryDequeue(out var address))
		{
			var site = ResolveSharedSite(_pinnedWebTileCache.Tiles, address);
			if (site != null) _browserChromeController.Show(site, IslandWindow.GetCompactScreenBounds(), IslandWindow.Scale);
		}
		while (_droppedFiles.TryDequeue(out var droppedPath))
		{
			AddIncomingShelfFile(droppedPath);
			if (!MediaFileClassifier.IsMediaFile(droppedPath) || !_settings.MediaInfoOnDrop)
				ShowNotification(GlimbarLocalization.Translate("On the shelf"), Path.GetFileName(droppedPath), null, 0f, NoticeGlyph.Files);
		}
		while (_incomingClipboardTexts.TryDequeue(out var text))
		{
			if (!_clipboardHistoryStore.TryCopyText(text)) continue;
			string preview = text.Length > 60 ? IslandRenderer.PreviewPrefix(text, 60) + "…" : text;
			ShowNotification(GlimbarLocalization.Translate("From your phone"),
				GlimbarLocalization.TranslateFormat("On the clipboard: {0}", preview), null, 0f, NoticeGlyph.Phone);
		}
	}

	private void AddIncomingShelfFile(string path)
	{
		bool added = _shelfPathsBeingAdded.Add(path);
		try
		{
			_shelfService.AddPaths([path]);
		}
		finally
		{
			if (added) _shelfPathsBeingAdded.Remove(path);
		}
	}

	internal static WebSite? ResolveSharedSite(IEnumerable<WebTile> tiles, string address)
	{
		var pinned = tiles.FirstOrDefault(tile => tile.Site.Key.Equals(address, StringComparison.OrdinalIgnoreCase)
			|| tile.Site.Url.Equals(address, StringComparison.OrdinalIgnoreCase));
		if (pinned != null) return pinned.Site;
		if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)
			|| (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
		return new WebSite("url:" + address, uri.Host, address);
	}

	internal static bool ShouldSyncAgentPort(AppSettings settings, AppSettings? previous) =>
		settings.AgentsEnabled && (previous is null || !previous.AgentsEnabled || settings.NotifyPort != previous.NotifyPort);

	private void ApplyIntegrationSettings(AppSettings settings, AppSettings? previous)
	{
		if (!settings.ObsEnabled)
		{
			if (previous?.ObsEnabled == true) _obsClient.Disconnect();
		}
		else if (previous is not { ObsEnabled: true } || settings.ObsAuto != previous.ObsAuto ||
			settings.ObsPort != previous.ObsPort || settings.ObsPasswordProtected != previous.ObsPasswordProtected)
		{
			if (settings.ObsAuto)
			{
				_obsClient.Configure(true, () =>
				{
					ObsConfig obsConfig = ObsConfig.LoadObsConfig();
					return (!obsConfig.Installed || !obsConfig.ServerEnabled) ? (Port: settings.ObsPort, Password: settings.ObsPassword) : (Port: obsConfig.Port, Password: obsConfig.AuthRequired ? obsConfig.Password : "");
				});
			}
			else
			{
				_obsClient.ConfigureManual(true, settings.ObsPort, settings.ObsPassword);
			}
		}
		if (ShouldSyncAgentPort(settings, previous))
		{
			Task.Run(() =>
			{
				AgentHookConfigurator.UpdateConfiguredHookPorts(settings.NotifyPort);
				AgentHookConfigurator.RefreshHookStatus();
			});
		}
		_notifyEndpoint.NotifyEndpointEnabled = settings.NotifyEndpoint;
		_notifyEndpoint.AgentsEnabled = settings.AgentsEnabled;
		if (settings.NotifyEndpoint || settings.AgentsEnabled)
		{
			_notifyEndpoint.StartListening(settings.NotifyPort);
		}
		else
		{
			_notifyEndpoint.StopListening();
		}
		if (settings.TickerSymbols != previous?.TickerSymbols)
		{
			ConfigurePriceTicker(settings.TickerSymbols);
		}
		ApplyChatSettings(settings, previous);
		if (previous is null || !settings.LaunchApps.SequenceEqual(previous.LaunchApps))
		{
			_pinnedAppLauncher.SetPinnedApps(settings.LaunchApps);
		}
		if (previous is null || !settings.WebPins.SequenceEqual(previous.WebPins) || !settings.HiddenWebSites.SequenceEqual(previous.HiddenWebSites))
		{
			_pinnedWebTileCache.Refresh(settings.WebPins, settings.HiddenWebSites);
			FetchWebPinIcons(settings.WebPins);
		}
		if (!settings.Reminders.SequenceEqual(_reminderStore.Reminders))
		{
			_reminderStore.ReplaceAll(settings.Reminders);
			ScheduleNextReminder();
		}
		if (previous is null || settings.ExportFolders != previous.ExportFolders)
		{
			_exportFolderWatcher.SetWatchFolders(settings.ExportFolders.Split(new char[3] { '\n', '\r', ';' }, StringSplitOptions.RemoveEmptyEntries));
		}
	}

	private void UpdateCurrentEventText(double nowSeconds)
	{
		if (!_activeDurationTracker.IsSessionActive)
		{
			_currentEventRemaining = "";
		}
		else if (_settings.MeetingCountdown && nowSeconds >= _nextEventRefreshAt)
		{
			_nextEventRefreshAt = nowSeconds + 15.0;
			DateTimeOffset now = DateTimeOffset.Now;
			CalendarEvent? current = SessionTimeline.GetCurrentEvent(_calendarSubscriptionService.GetUpcomingEvents(now.AddHours(-12.0), 10), now);
			_currentEventRemaining = current is null ? "" : SessionTimeline.FormatRemaining(current.End - now);
		}
	}
}
