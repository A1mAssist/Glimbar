using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	// One lazy snapshot per render pass. Preview and warm-up draws have their own lifetimes.
	internal sealed class PanelFrame(Func<double, PanelContent> build)
	{
		private PanelContent? _content;
		private double _now;
		private Action<SKCanvas>? _draw;
		private (IslandWindow Window, MediaSnapshot Media, SKImage? Artwork, HudContent Hud, DateTimeOffset Clock) _drawState;

		internal void Begin(double now)
		{
			_now = now;
			_content = null;
		}

		internal PanelContent Get() => _content ??= build(_now);

		internal void EnsureContent() => _content ??= build(_now);

		// RenderFrame calls draw synchronously. Reuse one delegate across monitors without
		// capturing a second copy of the entire panel or keeping artwork alive after a frame.
		internal void Present(IslandWindow window, MediaSnapshot media, SKImage? artwork, HudContent hud, DateTimeOffset clock)
		{
			_drawState = (window, media, artwork, hud, clock);
			try { window.RenderFrame(_draw ??= Draw); }
			finally { _drawState = default; }
		}

		private void Draw(SKCanvas canvas)
		{
			var (window, media, artwork, hud, clock) = _drawState;
			window.Renderer.DrawFrame(canvas, window.Scale, window.StageWidth, window.PanelController,
				media, artwork, hud, Get(), clock, _now);
		}

		// These pictures read the animation clock and renderer media only. Do not populate the
		// shared snapshot with partial data: another widget or monitor may still need it.
		internal PanelContent ForDesktop(WidgetTiles tile) =>
			tile is WidgetTiles.MusicCover or WidgetTiles.MusicRecord or WidgetTiles.Progress
				? new PanelContent { TimerNow = _now } : Get();
	}

	private Func<CaptureKind, IReadOnlyList<CaptureItem>>? _captureItems;
	private Func<string, SKImage?>? _captureThumbnail;
	private Func<string, SKImage?>? _shelfThumbnail;

	private PanelContent BuildPanelContent(double nowSeconds)
	{
		// The input handlers index these same snapshots until the next frame.
		_shelfItems = SnapshotItems(_shelfService.Items, _shelfItems);
		_clipboardEntries = SnapshotItems(GetVisibleClipboardEntries(), _clipboardEntries);
		var notices = _noticeGroups.Update(_noticeQueue.Snapshot);
		_webTiles = _pinnedWebTileCache.Tiles;
		_calendarEvents = DemoMode == "devices"
			? CreateDemoCalendarEvents()
			: _calendarSubscriptionService.GetUpcomingEvents(DateTimeOffset.Now, 2, _calendarEvents);
		_panelReminders = SnapshotItems(_reminderStore.Reminders, _panelReminders);

		bool fullscreen = _islandWindows.Any(window => window.IsFullscreenOrGame);
		var call = BuildCallState(nowSeconds);
		var quotes = _priceTicker?.GetQuotes() ?? Array.Empty<Quote>();
		var controls = BuildControlsState();

		return new PanelContent(
			Shelf: _shelfItems,
			ShelfDragOver: _shelfService.IsDragOver,
			Clipboard: _clipboardEntries,
			ClipboardScroll: _clipboardScroll,
			ClipboardCurrent: _clipboardHistoryStore.CurrentEntryKey,
			ClipboardCopied: nowSeconds < _clipboardFeedbackUntil ? _copiedClipboardText : null,
			Notices: notices,
			NoticesScroll: _noticeScrollOffset,
			Web: new WebState(_webTiles, _browserChromeController.CurrentSiteKey, _browserChromeController.IsVisible, _browserChromeController.HasWebView),
			ShelfTabAvailable: _settings.ShelfEnabled,
			PhoneTabAvailable: _settings.PhoneShare,
			Timer: _focusTimer,
			TimerNow: nowSeconds,
			Events: _calendarEvents,
			CalendarStatus: GetCalendarStatus(),
			Weather: _weatherService.WeatherSnapshot,
			Reminders: new RemindersState(_panelReminders, _remindersExpanded, DateTimeOffset.Now),
			Stats: _systemStatsReader.Current,
			Widgets: GetEnabledWidgetTiles(_settings),
			Fps: fullscreen ? _fpsCounterPermission.GetSmoothedFps() : null,
			OverlayItems: _settings.OverlayItems,
			Call: call,
			Obs: GetRecordingState(),
			Ticker: quotes,
			TickerStatus: GetTickerStatus(quotes),
			Tiles: _tileBoard.Tiles,
			Phone: DemoMode == "phone" ? DemoPhoneState.Value with { Receiving = _phoneReceiving } : GetPhoneShareState(),
			Controls: controls,
			Launcher: new LauncherState(_pinnedAppLauncher.Slots, _screenRecorder.IsRecording(), ScreenRecorder.IsCaptureSupported(),
				_captureItems ??= _captureLibraryWatcher.GetCaptures, _captureThumbnail ??= _captureLibraryWatcher.GetOrQueueThumbnail),
			Downloads: _downloadFolderWatcher.ActiveDownloads,
			Exports: _exportFolderWatcher.ActiveExports,
			Privacy: _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.Snapshot : PrivacySnapshot.None,
			CameraFrame: _cameraCaptureService.CameraFrame,
			CameraState: _cameraCaptureService.State,
			CallPreview: _callPreview,
			OutputName: controls.OutputName,
			InputName: controls.InputName,
			Picker: _devicePickerState,
			ControlList: GetControlListState(),
			Chat: GetChatPanelState(),
			Agents: GetAgentsPanelState(),
			ShelfThumbnail: _shelfThumbnail ??= _shelfThumbnailCache.GetOrRequest,
			ShelfScroll: Math.Clamp(_shelfScroll, 0f, Math.Max(0, _shelfItems.Count - 1)),
			ClipboardFilter: _clipFilter,
			Snippets: DemoMode == "clipboard" && _settings.Snippets.Count == 0 ? DemoSnippets : _settings.Snippets,
			Extras: BuildWidgetExtras(),
			NoticeOpen: _selectedNotice,
			PrivacyApps: _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.FilteredSensorUses : null,
			Idle: GetIdleShow(nowSeconds),
			Deck: _deckPanelState,
			ShelfSelect: _shelfSelection,
			NoticeFronts: _noticeGroups.Positions,
			NoticeExpanded: _noticeGroups.Expanded,
			FrameTimes: fullscreen && _settings.OverlayFrametime ? _fpsCounterPermission.FrameTimes : null,
			DownloadFraction: GetDownloadFraction(nowSeconds));
	}

	private ControlsState BuildControlsState() => new(
		Brightness: _displayBrightnessController.Snapshot,
		Volume: _audioOutputService.VolumeSnapshot,
		NightLight: _nightLightEnabled,
		NightLightAvailable: _nightLightAvailable,
		Bluetooth: _bluetoothRadioController.IsOn,
		BluetoothAvailable: _bluetoothRadioController.IsAvailable,
		WiFi: _wifiRadioController.IsOn,
		WiFiAvailable: _wifiRadioController.IsAvailable,
		FocusAssist: _controlsFocusAssist,
		FocusAssistAvailable: _focusAssistAvailable,
		Power: _powerStatusMonitor.Snapshot,
		PowerMode: _powerModeText,
		BatteryDetail: GetBatteryTimeText(),
		Tiles: BuildControlTiles(),
		OutputName: _audioOutputName,
		InputName: _audioInputName,
		Mic: _audioSessionMonitor.MicSnapshot,
		NightLightStrength: _nightLightStrength,
		Plans: _selectedPowerPlanRow);

	private string GetCalendarStatus()
	{
		if (_settings.CalendarIcsUrl.Length == 0)
			return GlimbarLocalization.Translate("Add an .ics link in settings");

		return GlimbarLocalization.Translate(_calendarSubscriptionService.GetLastError().Length > 0
			? "Calendar unavailable" : "No upcoming events");
	}

	private ObsState GetRecordingState()
	{
		bool recording = _screenRecorder.IsRecording();
		var obs = _obsClient.ObsState;
		return (recording || DemoRecording) && !obs.Active
			? new ObsState(true, true, false, recording ? _screenRecorder.StartTimeSeconds : 0, 0, "Screen")
			: obs;
	}

	private string GetTickerStatus(IReadOnlyList<Quote> quotes)
	{
		if (_priceTicker is null || !_priceTicker.HasSymbols() || quotes.Count != 0)
			return "";
		string status = _priceTicker.GetStatusMessage();
		return GlimbarLocalization.Translate(status.Length > 0 ? status : "Loading prices");
	}

	private float? GetDownloadFraction(double nowSeconds)
	{
		bool active = _downloadFolderWatcher.HasActiveDownloads();
		float? progress = active ? TaskProgressEstimator.Estimate(_taskbarShellHost?.ShellState.Windows) : null;
		return _stickyValue.Update(progress, active, nowSeconds);
	}

	internal static IReadOnlyList<T> SnapshotItems<T>(IReadOnlyList<T> current, IReadOnlyList<T> previous) where T : class
	{
		if (current.Count != previous.Count)
			return [.. current];
		for (int index = 0; index < current.Count; index++)
			if (!ReferenceEquals(current[index], previous[index]))
				return [.. current];
		return previous;
	}
}
