using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Integrations;
using Glimbar.Core.Proxy;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public record struct PanelContent(
	IReadOnlyList<ShelfItem> Shelf,
	bool ShelfDragOver,
	IReadOnlyList<ClipboardEntry> Clipboard,
	float ClipboardScroll,
	string? ClipboardCurrent,
	string? ClipboardCopied,
	IReadOnlyList<NoticeEntry> Notices,
	float NoticesScroll,
	bool ShelfTabAvailable,
	bool PhoneTabAvailable,
	FocusTimer Timer,
	double TimerNow,
	IReadOnlyList<CalendarEvent> Events,
	string CalendarStatus,
	WeatherSnapshot Weather,
	RemindersState Reminders,
	StatsSnapshot Stats,
	IReadOnlyList<WidgetTiles> Widgets,
	float? Fps,
	OverlayItem OverlayItems,
	CallState Call,
	RecordingActivity Recording,
	IReadOnlyList<Quote> Ticker,
	string TickerStatus,
	IReadOnlyList<Tile> Tiles,
	PhoneShareState Phone,
	ControlsState Controls,
	LauncherState Launcher,
	IReadOnlyList<DownloadProgress> Downloads,
	IReadOnlyList<ExportProgress> Exports,
	PrivacySnapshot Privacy,
	CameraFrame? CameraFrame,
	CameraState CameraState,
	bool CallPreview,
	string OutputName,
	string InputName,
	DevicePickerState Picker,
	ControlListState ControlList,
	AgentsPanelState Agents,
	Func<string, SKImage?>? ShelfThumbnail = null,
	float ShelfScroll = 0f,
	ClipFilter ClipboardFilter = ClipFilter.All,
	IReadOnlyList<Snippet>? Snippets = null,
	WidgetExtras Extras = default,
	NoticeEntry? NoticeOpen = null,
	IReadOnlyList<SensorUse>? PrivacyApps = null,
	IdleShow Idle = default,
	ShelfSelection? ShelfSelect = null,
	IReadOnlyDictionary<string, int>? NoticeFronts = null,
	IReadOnlySet<string>? NoticeExpanded = null,
	FrameTimeGraph? FrameTimes = null,
	float? DownloadFraction = null,
	ProxySnapshot? Proxy = null,
	bool ProxyListOpen = false,
	int ProxyScroll = 0)
{
	public static readonly PanelContent Empty = new(
		Shelf: Array.Empty<ShelfItem>(),
		ShelfDragOver: false,
		Clipboard: Array.Empty<ClipboardEntry>(),
		ClipboardScroll: 0f,
		ClipboardCurrent: null,
		ClipboardCopied: null,
		Notices: Array.Empty<NoticeEntry>(),
		NoticesScroll: 0f,
		ShelfTabAvailable: false,
		PhoneTabAvailable: false,
		Timer: new FocusTimer(),
		TimerNow: 0,
		Events: Array.Empty<CalendarEvent>(),
		CalendarStatus: "",
		Weather: WeatherSnapshot.Empty,
		Reminders: new RemindersState(Array.Empty<Reminder>(), false, default),
		Stats: new StatsSnapshot(0f, null, 0f, 0d, 0d, 0d, 0d),
		Widgets: Array.Empty<WidgetTiles>(),
		Fps: null,
		OverlayItems: default,
		Call: new CallState(false, TimeSpan.Zero, false),
		Recording: new RecordingActivity(false, 0d),
		Ticker: Array.Empty<Quote>(),
		TickerStatus: "",
		Tiles: Array.Empty<Tile>(),
		Phone: new PhoneShareState(false, "", Array.Empty<bool[]>(), 0, 0),
		Controls: new ControlsState(default, default, false, false, false, false, false, false, false, false, default, "", ""),
		Launcher: new LauncherState(Array.Empty<LaunchSlot>(), false, false),
		Downloads: Array.Empty<DownloadProgress>(),
		Exports: Array.Empty<ExportProgress>(),
		Privacy: default,
		CameraFrame: null,
		CameraState: default,
		CallPreview: false,
		OutputName: "",
		InputName: "",
		Picker: DevicePickerState.Empty,
		ControlList: ControlListState.Empty,
		Agents: AgentsPanelState.Empty,
		Extras: new WidgetExtras(null, null, null, "", null));
}
