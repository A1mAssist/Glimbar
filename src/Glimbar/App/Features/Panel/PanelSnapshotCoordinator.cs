using System;
using System.Collections.Generic;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelSnapshotCoordinator
{
	private readonly SettingsCoordinator _settings;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly PanelContentCache _panelContent;
	private readonly ProxyCoordinator _proxy;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly NotificationCoordinator _notifications;
	private readonly DemoCoordinator _demo;
	private readonly FocusTimerCoordinator _focus;
	private readonly WeatherService _weather;
	private readonly RemindersCoordinator _reminders;
	private readonly SystemStatsCoordinator _systemStats;
	private readonly WidgetCoordinator _widgets;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
	private readonly DisplayBrightnessController _brightness;
	private readonly CaptureCoordinator _capture;
	private readonly BackgroundServicesCoordinator _background;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly PrivacyConsentMonitor _privacy;
	private readonly LiveActivityCoordinator _activity;
	private readonly ControlListCoordinator _controlList;
	private readonly AgentsCoordinator _agents;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private IReadOnlyList<CalendarEvent> _calendarEvents = Array.Empty<CalendarEvent>();

	internal PanelSnapshotCoordinator(
		SettingsCoordinator settings,
		IReadOnlyList<IslandWindow> islandWindows,
		PanelContentCache panelContent,
		ProxyCoordinator proxy,
		ShelfCoordinator shelf,
		ClipboardCoordinator clipboard,
		NotificationCoordinator notifications,
		DemoCoordinator demo,
		FocusTimerCoordinator focus,
		WeatherService weather,
		RemindersCoordinator reminders,
		SystemStatsCoordinator systemStats,
		WidgetCoordinator widgets,
		QuickSettingsCoordinator quickSettings,
		DeviceConnectivityCoordinator connectivity,
		PowerCoordinator power,
		AudioCoordinator audio,
		DisplayBrightnessController brightness,
		CaptureCoordinator capture,
		BackgroundServicesCoordinator background,
		PhoneShareCoordinator phoneShare,
		PrivacyConsentMonitor privacy,
		LiveActivityCoordinator activity,
		ControlListCoordinator controlList,
		AgentsCoordinator agents,
		TaskbarOverlayCoordinator taskbarOverlays)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_panelContent = panelContent;
		_proxy = proxy;
		_shelf = shelf;
		_clipboard = clipboard;
		_notifications = notifications;
		_demo = demo;
		_focus = focus;
		_weather = weather;
		_reminders = reminders;
		_systemStats = systemStats;
		_widgets = widgets;
		_quickSettings = quickSettings;
		_connectivity = connectivity;
		_power = power;
		_audio = audio;
		_brightness = brightness;
		_capture = capture;
		_background = background;
		_phoneShare = phoneShare;
		_privacy = privacy;
		_activity = activity;
		_controlList = controlList;
		_agents = agents;
		_taskbarOverlays = taskbarOverlays;
	}

	internal IReadOnlyList<CalendarEvent> CalendarEvents => _calendarEvents;

	internal static bool NeedsPanel(CardPanelController controller) =>
		controller.Mode == IslandMode.Expanded || controller.IsFadingOutPanel;

	internal PanelContent Build(double nowSeconds, bool islandOnly = false)
	{
		_proxy.RefreshRelevance();
		bool full = !islandOnly;
		bool fullscreen = false;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			fullscreen |= window.IsFullscreenOrGame;
			if (!window.IsHidden && NeedsPanel(window.PanelController)) full = true;
		}
		var settings = _settings.Current;
		var idle = _panelContent.GetIdleShow(settings);
		bool needsCalendar = full || idle.Face == IdleFaceKind.NextEvent;
		var now = needsCalendar ? DateTimeOffset.Now : default;
		if (needsCalendar)
			_calendarEvents = _panelContent.GetCalendarEvents(now, _demo.Mode, _calendarEvents);

		// Both slots can still be fading from a previous activity. Keep all live values
		// current, but don't visit panels or borrow their images for a compact frame.
		bool recording = _capture.IsRecording;
		var live = PanelContent.Empty with
		{
			Idle = idle,
			Timer = _focus.Timer,
			TimerNow = nowSeconds,
			Events = _calendarEvents,
			Weather = _weather.WeatherSnapshot,
			Stats = _systemStats.Current,
			Fps = fullscreen ? _systemStats.GetSmoothedFps() : null,
			FrameTimes = fullscreen && settings.OverlayFrametime ? _systemStats.FrameTimes : null,
			OverlayItems = settings.OverlayItems,
			Call = _audio.BuildCallState(nowSeconds, _background.CurrentEventRemaining),
			Recording = recording || DemoEnvironment.Recording
				? new RecordingActivity(true, recording ? _capture.RecordingStartTimeSeconds : 0) : RecordingActivity.Empty,
			Controls = full ? BuildControlsState() : PanelContent.Empty.Controls with { Power = _power.Snapshot },
			Downloads = _activity.ActiveDownloads,
			DownloadFraction = _panelContent.GetDownloadFraction(nowSeconds, _activity.HasActiveDownloads(), _taskbarOverlays.ShellHost?.ShellState.Windows),
			Exports = _background.ActiveExports,
			Privacy = settings.ShowPrivacyIndicator ? _privacy.Snapshot : PrivacySnapshot.None,
			Agents = _agents.GetPanelState()
		};
		if (!full) return live;

		_clipboard.EnsurePanelSnapshot();
		return _panelContent.Build(live, new PanelContentInputs
		{
			Settings = settings,
			DemoMode = _demo.Mode,
			ShelfItems = _shelf.SyncRenderedItems(),
			ShelfDragOver = _shelf.IsDragOver,
			ShelfScroll = _shelf.PanelScroll,
			ClipboardEntries = _clipboard.Entries,
			ClipboardScroll = _clipboard.ScrollOffset,
			ClipboardCurrent = _clipboard.CurrentEntryKey,
			ClipboardCopied = _clipboard.CopiedText(nowSeconds),
			ClipboardFilter = _clipboard.Filter,
			Notices = _notifications.UpdatePanelNotices(),
			NoticesScroll = _notifications.ScrollOffset,
			NoticeFronts = _notifications.NoticeFronts,
			NoticeExpanded = _notifications.NoticeExpanded,
			SelectedNotice = _notifications.SelectedNotice,
			Reminders = _reminders.GetPanelState(now),
			Widgets = _widgets.GetEnabledWidgetTiles(settings),
			Ticker = _background.PriceTicker?.GetQuotes() ?? Array.Empty<Quote>(),
			PriceTicker = _background.PriceTicker,
			Tiles = _background.Tiles,
			Phone = _demo.Mode == "phone" ? _phoneShare.DemoState with { Receiving = _phoneShare.Receiving } : _phoneShare.GetShareState(),
			PrivacyApps = settings.ShowPrivacyIndicator ? _privacy.FilteredSensorUses : null,
			CameraFrame = _activity.CameraFrame,
			CameraState = _activity.CameraState,
			CallPreview = _audio.CallPreview,
			Picker = _audio.Picker,
			ControlListKind = _controlList.Kind,
			ControlListRows = _controlList.DisplayRows,
			ControlListMessage = _controlList.Message,
			ControlListScroll = _controlList.Scroll,
			Extras = _widgets.BuildWidgetExtras(now),
			ShelfSelect = _shelf.Selection,
			Proxy = _demo.Mode == "proxy" ? ProxyCoordinator.CreateDemoSnapshot(nowSeconds) : _proxy.Snapshot,
			ProxyListOpen = _proxy.NodeListOpen,
			ProxyScroll = _proxy.NodeScroll
		});
	}

	private ControlsState BuildControlsState() => new(
		Brightness: _brightness.Snapshot,
		Volume: _audio.VolumeSnapshot,
		NightLight: _quickSettings.NightLightEnabled,
		NightLightAvailable: _quickSettings.NightLightAvailable,
		Bluetooth: _connectivity.BluetoothOn,
		BluetoothAvailable: _connectivity.BluetoothAvailable,
		WiFi: _connectivity.WifiOn,
		WiFiAvailable: _connectivity.WifiAvailable,
		FocusAssist: _quickSettings.FocusAssist,
		FocusAssistAvailable: _quickSettings.FocusAssistAvailable,
		Power: _power.Snapshot,
		PowerMode: _power.PowerModeText,
		BatteryDetail: _power.BatteryDetail,
		Tiles: _quickSettings.BuildControlTiles(),
		OutputName: _audio.OutputName,
		InputName: _audio.InputName,
		Mic: _audio.MicSnapshot,
		NightLightStrength: _quickSettings.NightLightStrength,
		Plans: _power.SelectedPlanRow) { AppMixerEnabled = _audio.AppVolumeEnabled };
}
