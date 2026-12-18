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
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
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

	internal PanelContent Build(double nowSeconds)
	{
		_proxy.RefreshRelevance();
		var now = DateTimeOffset.Now;
		_shelf.SyncRenderedItems();
		_clipboard.EnsurePanelSnapshot();
		var notices = _notifications.UpdatePanelNotices();
		_calendarEvents = _panelContent.GetCalendarEvents(now, _demo.Mode, _calendarEvents);
		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsFullscreenOrGame)
			{
				fullscreen = true;
				break;
			}
		}
		var settings = _settings.Current;
		var call = _audio.BuildCallState(nowSeconds, _background.CurrentEventRemaining);
		var quotes = _background.PriceTicker?.GetQuotes() ?? Array.Empty<Quote>();
		bool recording = _capture.IsRecording;
		return _panelContent.Build(new PanelContentInputs
		{
			NowSeconds = nowSeconds,
			Now = now,
			Settings = settings,
			DemoMode = _demo.Mode,
			Timer = _focus.Timer,
			ShelfItems = _shelf.RenderedItems,
			ShelfDragOver = _shelf.IsDragOver,
			ShelfScroll = _shelf.PanelScroll,
			ClipboardEntries = _clipboard.Entries,
			ClipboardScroll = _clipboard.ScrollOffset,
			ClipboardCurrent = _clipboard.CurrentEntryKey,
			ClipboardCopied = _clipboard.CopiedText(nowSeconds),
			ClipboardFilter = _clipboard.Filter,
			Notices = notices,
			NoticesScroll = _notifications.ScrollOffset,
			NoticeFronts = _notifications.NoticeFronts,
			NoticeExpanded = _notifications.NoticeExpanded,
			SelectedNotice = _notifications.SelectedNotice,
			Events = _calendarEvents,
			Weather = _weather.WeatherSnapshot,
			Reminders = _reminders.GetPanelState(now),
			Stats = _systemStats.Current,
			Widgets = _widgets.GetEnabledWidgetTiles(settings),
			Fps = fullscreen ? _systemStats.GetSmoothedFps() : null,
			FrameTimes = fullscreen && settings.OverlayFrametime ? _systemStats.FrameTimes : null,
			OverlayItems = settings.OverlayItems,
			Call = call,
			RecordingActive = recording || DemoEnvironment.Recording,
			RecordingStartedSeconds = recording ? _capture.RecordingStartTimeSeconds : 0,
			Ticker = quotes,
			PriceTicker = _background.PriceTicker,
			Tiles = _background.Tiles,
			Phone = _demo.Mode == "phone" ? _phoneShare.DemoState with { Receiving = _phoneShare.Receiving } : _phoneShare.GetShareState(),
			Controls = BuildControlsState(),
			Downloads = _activity.ActiveDownloads,
			DownloadsActive = _activity.HasActiveDownloads(),
			TaskbarWindows = _taskbarOverlays.ShellHost?.ShellState.Windows,
			Exports = _background.ActiveExports,
			Privacy = _privacy.Snapshot,
			PrivacyApps = settings.ShowPrivacyIndicator ? _privacy.FilteredSensorUses : null,
			CameraFrame = _activity.CameraFrame,
			CameraState = _activity.CameraState,
			CallPreview = _audio.CallPreview,
			Picker = _audio.Picker,
			ControlListKind = _controlList.Kind,
			ControlListRows = _controlList.DisplayRows,
			ControlListMessage = _controlList.Message,
			ControlListScroll = _controlList.Scroll,
			Agents = _agents.GetPanelState(),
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
		Plans: _power.SelectedPlanRow);
}
