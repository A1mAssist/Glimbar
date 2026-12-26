using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Background;

internal sealed class BackgroundServicesCoordinator : IDisposable
{
	private const double BackgroundMaintenanceSeconds = 0.25;

	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly AudioCoordinator _audio;
	private readonly CardRecorderCoordinator _cardRecorder;
	private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly WallpaperCoordinator _wallpaper;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly ControlListCoordinator _controlList;
	private readonly ClipboardCoordinator _clipboard;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly ShelfCoordinator _shelf;
	private readonly CaptureCoordinator _capture;
	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly MediaCoordinator _media;
	private readonly AgentsCoordinator _agents;
	private readonly NotificationCoordinator _notifications;
	private readonly RemindersCoordinator _reminders;
	private readonly PinnedAppLauncher _pinnedAppLauncher;
	private readonly HudCoordinator _hud;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly CalendarSubscriptionService _calendarSubscriptionService;
	private readonly DisplayCoordinator _display;
	private readonly WidgetCoordinator _widgets;
	private readonly IslandPanelState _panelState;
	private readonly Action _invalidateIsland;
	private readonly ExportFolderWatcher _exportFolderWatcher;
	private readonly MaintenanceCadence _maintenance = new(BackgroundMaintenanceSeconds);
	private readonly NotifyEndpointServer _notifyEndpoint = new NotifyEndpointServer();
	private PriceTicker? _priceTicker;
	private readonly object _tileBoardLock = new object();
	private volatile TileBoard _tileBoard = TileBoard.Empty;
	private string _currentEventRemaining = "";
	private double _nextEventRefreshAt;
	private double _nextTileExpiryAt;
	private double _nextBrightnessRefreshAt;
	private double _nextBrightnessIdleRefreshAt;
	private IslandWindow? _brightnessDragWindow;

	internal BackgroundServicesCoordinator(
		SettingsCoordinator settingsCoordinator,
		IReadOnlyList<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
		AudioCoordinator audio,
		CardRecorderCoordinator cardRecorder,
		PerformanceDiagnosticsCoordinator performance,
		WallpaperCoordinator wallpaper,
		QuickSettingsCoordinator quickSettings,
		ControlListCoordinator controlList,
		ClipboardCoordinator clipboard,
		PhoneShareCoordinator phoneShare,
		ShelfCoordinator shelf,
		CaptureCoordinator capture,
		ProxyCoordinator proxyCoordinator,
		MediaCoordinator media,
		AgentsCoordinator agents,
		NotificationCoordinator notifications,
		RemindersCoordinator reminders,
		PinnedAppLauncher pinnedAppLauncher,
		HudCoordinator hud,
		DisplayBrightnessController displayBrightnessController,
		CalendarSubscriptionService calendarSubscriptionService,
		DisplayCoordinator display,
		WidgetCoordinator widgets,
		IslandPanelState panelState,
		Action invalidateIsland)
	{
		_settingsCoordinator = settingsCoordinator;
		_islandWindows = islandWindows;
		_audio = audio;
		_cardRecorder = cardRecorder;
		_performance = performance;
		_wallpaper = wallpaper;
		_quickSettings = quickSettings;
		_controlList = controlList;
		_clipboard = clipboard;
		_phoneShare = phoneShare;
		_shelf = shelf;
		_capture = capture;
		_proxyCoordinator = proxyCoordinator;
		_media = media;
		_agents = agents;
		_notifications = notifications;
		_reminders = reminders;
		_pinnedAppLauncher = pinnedAppLauncher;
		_hud = hud;
		_displayBrightnessController = displayBrightnessController;
		_calendarSubscriptionService = calendarSubscriptionService;
		_display = display;
		_widgets = widgets;
		_panelState = panelState;
		_invalidateIsland = invalidateIsland;
		_exportFolderWatcher = new ExportFolderWatcher(uptimeStopwatch);
	}

	internal ExportFolderWatcher ExportWatcher => _exportFolderWatcher;

	internal NotifyEndpointServer NotifyEndpoint => _notifyEndpoint;

	internal PriceTicker? PriceTicker => _priceTicker;

	internal IReadOnlyList<Tile> Tiles => _tileBoard.Tiles;

	internal bool HasTiles => _tileBoard.Count > 0;

	internal IReadOnlyList<ExportProgress> ActiveExports => _exportFolderWatcher.ActiveExports;

	internal string CurrentEventRemaining => _currentEventRemaining;

	internal bool HasActiveExports() => _exportFolderWatcher.HasActiveExports();

	internal bool NeedsExportPolling() => _exportFolderWatcher.NeedsPolling();

	internal void PollExports() => _exportFolderWatcher.PollExports();

	internal void SetPriceTickerPanelVisible(bool visible) => _priceTicker?.SetWidgetPanelVisible(visible);

	internal void SetBrightnessDragWindow(IslandWindow window) => _brightnessDragWindow = window;

	internal void UpsertTiles(IReadOnlyList<TilePayload> tiles, DateTimeOffset now)
	{
		lock (_tileBoardLock)
		{
			TileBoard board = _tileBoard;
			foreach (TilePayload tile in tiles)
				board = board.Upsert(tile, now);
			_tileBoard = board;
		}
	}

	internal void WireBackgroundServices()
	{
		_exportFolderWatcher.RefreshRequested += _invalidateIsland;
		_exportFolderWatcher.ExportCompleted += (ExportDone export) =>
		{
			_notifications.Show(GlimbarLocalization.Translate("Export done"), GlimbarLocalization.TranslateFormat("{0}, {1} in {2}", export.Name, PartialFileMonitor.FormatBytes(export.Bytes), GrowingFileMonitor.FormatDuration(export.Seconds)), null, 0f, NoticeGlyph.Media);
		};
		_shelf.WireBackgroundServices();
		_capture.WireBackgroundServices();
		_notifyEndpoint.NotificationRequested += _notifications.HandleNotifyRequest;
		_agents.Wire(_notifyEndpoint);
		_notifyEndpoint.TileReceived += HandleTilePayload;
		_notifyEndpoint.ShelfPathReceived += (string droppedFilePath) =>
		{
			_shelf.EnqueueDroppedFile(droppedFilePath);
			_invalidateIsland();
		};
		_phoneShare.Wire();
		_proxyCoordinator.Wire();
		_media.Wire();
		_cardRecorder.Subscribe();
	}

	public void Dispose()
	{
		_capture.Dispose();
		_pinnedAppLauncher.Dispose();
		_exportFolderWatcher.Dispose();
		_cardRecorder.Dispose();
		_notifyEndpoint.Dispose();
		_priceTicker?.Dispose();
		_phoneShare.Dispose();
	}

	internal static bool ShouldSyncAgentPort(AppSettings settings, AppSettings? previous) =>
		settings.AgentsEnabled && (previous is null || !previous.AgentsEnabled || settings.NotifyPort != previous.NotifyPort);

	internal void ApplyIntegrationSettings(AppSettings settings, AppSettings? previous)
	{
		_performance.SetFrameTimingsEnabled(settings.PerformanceDiagnostics);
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
		if (previous is null || !settings.LaunchApps.SequenceEqual(previous.LaunchApps))
		{
			_pinnedAppLauncher.SetPinnedApps(settings.LaunchApps);
		}
		_reminders.ApplySettings(settings);
		// Unlike downloads and captures, exports have no initial scan. Arm them early, off-thread.
		if (previous is null ? !string.IsNullOrWhiteSpace(settings.ExportFolders) : settings.ExportFolders != previous.ExportFolders)
		{
			_ = _exportFolderWatcher.SetWatchFoldersAsync(settings.ExportFolders.Split(['\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries));
		}
	}

	internal void TickSystemServices(double nowSeconds, bool invalidated = false)
	{
		// Recording safety, volume HUD timing and queued notices stay on every loop pass.
		_cardRecorder.Tick(nowSeconds);
		_audio.TickBackground(nowSeconds, IsVolumeHudActive(nowSeconds));
		DrainIncomingItems();
		bool maintenanceDue = _maintenance.Consume(nowSeconds, invalidated);
		bool controlsOpen = _panelState.HasOpenControlsPanel();
		if (maintenanceDue || controlsOpen || _panelState.IsExpanded(CardPanel.Call))
			TickDeviceControls(nowSeconds);
		if (maintenanceDue)
		{
			_performance.UpdatePerformanceBudget();
			_performance.DetectOverlayModules(nowSeconds);
			_wallpaper.Tick(nowSeconds);
			_quickSettings.WarnCreativeAppNightLight(nowSeconds);
			TickScriptTiles(nowSeconds);
			_phoneShare.Tick(nowSeconds);
		}
	}

	internal void UpdateCurrentEventText(double nowSeconds)
	{
		if (!_audio.IsCallSessionActive)
		{
			_currentEventRemaining = "";
		}
		else if (_settingsCoordinator.Current.MeetingCountdown && nowSeconds >= _nextEventRefreshAt)
		{
			_nextEventRefreshAt = nowSeconds + 15.0;
			DateTimeOffset now = DateTimeOffset.Now;
			CalendarEvent? current = SessionTimeline.GetCurrentEvent(_calendarSubscriptionService.GetUpcomingEvents(now.AddHours(-12.0), 10), now);
			_currentEventRemaining = current is null ? "" : SessionTimeline.FormatRemaining(current.End - now);
		}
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
				_priceTicker.QuotesChanged += _invalidateIsland;
				_priceTicker.AlertTriggered += symbol => _notifications.Show(GlimbarLocalization.Translate("Price alert"), symbol, null, 0f, NoticeGlyph.Chart);
				_priceTicker.SetWidgetPanelVisible(_widgets.IsWidgetPanelVisible());
			}
			_priceTicker.ConfigureSymbolsAndAlerts(expression);
		}
		bool visible = _priceTicker?.HasSymbols() == true;
		_display.ForEachCardPanel(panel => panel.SetTickerStripVisible(visible));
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
			_notifications.Publish(notification, null, 5f);
		}
		_invalidateIsland();
	}

	private void TickDeviceControls(double nowSeconds)
	{
		bool callOpen = _panelState.IsExpanded(CardPanel.Call);
		bool controlsOpen = _panelState.HasOpenControlsPanel();
		_audio.Tick(nowSeconds, callOpen, controlsOpen,
			controlsOpen && ControlTileLayout.HasAudioDeviceSelector(_quickSettings.BuildControlTiles()));
		_controlList.Tick(nowSeconds, controlsOpen);
		_clipboard.Tick(nowSeconds);
		if (controlsOpen)
		{
			IslandWindow? window = null;
			foreach (IslandWindow candidate in _islandWindows)
			{
				if (IslandPanelState.IsControlsPanelOpen(candidate))
				{
					window = candidate;
					break;
				}
			}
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
		else
		{
			if (_brightnessDragWindow != null)
			{
				_brightnessDragWindow = null;
				if (_islandWindows.Count > 0)
					_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(_islandWindows[0].Monitor));
			}
			// External monitors have no brightness event; a slow check catches their own buttons.
			if (nowSeconds >= _nextBrightnessIdleRefreshAt)
			{
				_nextBrightnessIdleRefreshAt = nowSeconds + 15;
				_displayBrightnessController.RefreshBrightnessIfDue();
			}
		}
		_quickSettings.Tick(nowSeconds, controlsOpen);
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
		foreach (IslandWindow window in _islandWindows)
			window.PanelController.SetTilesEnabled(hasTiles);
	}

	private void DrainIncomingItems()
	{
		_shelf.DrainPhoneFiles();
		_capture.DrainSavedNotices();
		_shelf.DrainDroppedFiles();
		_clipboard.DrainIncomingTexts();
	}

	private bool IsVolumeHudActive(double nowSeconds)
	{
		if (_hud.HasPending(HudKind.Volume)) return true;
		if (_hud.Kind == HudKind.Volume && _hud.VisibleUntil > nowSeconds) return true;
		foreach (IslandWindow window in _islandWindows)
			if (window.PanelController.HudProgress > 0.001f)
				return true;
		return false;
	}
}
