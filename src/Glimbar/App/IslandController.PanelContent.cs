using System;
using Glimbar.App.Features.Proxy;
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
			PanelContent content = Get();
			if (content.Idle.Face == IdleFaceKind.Pet && window.PetSession is { } pet)
			{
				PetPose pose = pet.Update(_now, !window.Renderer.ReduceMotion);
				content = content with { Idle = content.Idle with { Pose = pose } };
			}
			window.Renderer.DrawFrame(canvas, window.Scale, window.StageWidth, window.PanelController,
				media, artwork, hud, content, clock, _now);
		}

		// These pictures read the animation clock and renderer media only. Do not populate the
		// shared snapshot with partial data: another widget or monitor may still need it.
		internal PanelContent ForDesktop(WidgetTiles tile) =>
			tile is WidgetTiles.MusicCover or WidgetTiles.MusicRecord or WidgetTiles.Progress
				? PanelContent.Empty with { TimerNow = _now } : Get();
	}

	private Func<CaptureKind, IReadOnlyList<CaptureItem>>? _captureItems;
	private Func<string, SKImage?>? _captureThumbnail;
	private Func<string, SKImage?>? _shelfThumbnail;

	private PanelContent BuildPanelContent(double nowSeconds)
	{
		_proxyCoordinator.RefreshRelevance();
		var now = DateTimeOffset.Now;
		// The input handlers index these same snapshots until the next frame.
		var shelfItems = _shelfService.Items;
		if (!ReferenceEquals(shelfItems, _shelfItems))
			_shelfItems = shelfItems;
		EnsurePanelClipboardSnapshot();
		var notices = _noticeGroups.Update(_noticeQueue.Snapshot);
		var events = GetPanelCalendarEvents(now);
		_panelReminders = SnapshotItems(_reminderStore.Reminders, _panelReminders);

		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsFullscreenOrGame)
			{
				fullscreen = true;
				break;
			}
		}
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
			ShelfTabAvailable: _settings.ShelfEnabled,
			PhoneTabAvailable: _settings.PhoneShare,
			Timer: _focusTimer,
			TimerNow: nowSeconds,
			Events: events,
			CalendarStatus: GetPanelCalendarStatus(),
			Weather: _weatherService.WeatherSnapshot,
			Reminders: new RemindersState(_panelReminders, _remindersExpanded, now),
			Stats: _systemStatsReader.Current,
			Widgets: GetEnabledWidgetTiles(_settings),
			Fps: fullscreen ? _fpsCounterPermission.GetSmoothedFps() : null,
			OverlayItems: _settings.OverlayItems,
			Call: call,
			Recording: GetRecordingState(),
			Ticker: quotes,
			TickerStatus: GetPanelTickerStatus(quotes),
			Tiles: _tileBoard.Tiles,
			Phone: DemoMode == "phone" ? _phoneShare.DemoState with { Receiving = _phoneShare.Receiving } : _phoneShare.GetShareState(),
			Controls: controls,
			Launcher: GetPanelLauncherState(),
			Downloads: _downloadFolderWatcher.ActiveDownloads,
			Exports: _exportFolderWatcher.ActiveExports,
			Privacy: _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.Snapshot : PrivacySnapshot.None,
			CameraFrame: _cameraCaptureService.CameraFrame,
			CameraState: _cameraCaptureService.State,
			CallPreview: _callPreview,
			OutputName: controls.OutputName,
			InputName: controls.InputName,
			Picker: _devicePickerState,
			ControlList: GetPanelControlListState(),
			Agents: GetAgentsPanelState(),
			ShelfThumbnail: _shelfThumbnail ??= _shelfThumbnailCache.GetOrRequest,
			ShelfScroll: Math.Clamp(_shelfScroll, 0f, Math.Max(0, _shelfItems.Count - 1)),
			ClipboardFilter: _clipFilter,
			Snippets: DemoMode == "clipboard" && _settings.Snippets.Count == 0 ? DemoSnippets : _settings.Snippets,
			Extras: BuildWidgetExtras(now),
			NoticeOpen: _selectedNotice,
			PrivacyApps: _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.FilteredSensorUses : null,
			Idle: GetPanelIdleShow(nowSeconds),
			ShelfSelect: _shelfSelection,
			NoticeFronts: _noticeGroups.Positions,
			NoticeExpanded: _noticeGroups.Expanded,
			FrameTimes: fullscreen && _settings.OverlayFrametime ? _fpsCounterPermission.FrameTimes : null,
			DownloadFraction: GetDownloadFraction(nowSeconds),
			Proxy: DemoMode == "proxy" ? ProxyCoordinator.CreateDemoSnapshot(nowSeconds) : _proxyCoordinator.Snapshot,
			ProxyListOpen: _proxyCoordinator.NodeListOpen,
			ProxyScroll: _proxyCoordinator.NodeScroll);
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

	private RecordingActivity GetRecordingState()
	{
		bool recording = _screenRecorder.IsRecording();
		return recording || DemoRecording
			? new RecordingActivity(true, recording ? _screenRecorder.StartTimeSeconds : 0)
			: RecordingActivity.Empty;
	}

	private float? GetDownloadFraction(double nowSeconds)
	{
		bool active = _downloadFolderWatcher.HasActiveDownloads();
		float? progress = active ? GetPanelTaskProgress(_taskbarShellHost?.ShellState.Windows) : null;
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
