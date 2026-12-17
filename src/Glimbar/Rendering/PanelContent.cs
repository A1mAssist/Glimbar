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
	int ProxyScroll = 0);
