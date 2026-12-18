using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Integrations;
using Glimbar.Core.Proxy;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Panel;

// Controller-owned values sampled once per content build. The cache owns everything derived
// from them; nothing here holds a controller reference.
internal sealed class PanelContentInputs
{
	internal required double NowSeconds { get; init; }
	internal required DateTimeOffset Now { get; init; }
	internal required AppSettings Settings { get; init; }
	internal required string? DemoMode { get; init; }
	internal required FocusTimer Timer { get; init; }
	internal required IReadOnlyList<ShelfItem> ShelfItems { get; init; }
	internal required bool ShelfDragOver { get; init; }
	internal required float ShelfScroll { get; init; }
	internal required IReadOnlyList<ClipboardEntry> ClipboardEntries { get; init; }
	internal required float ClipboardScroll { get; init; }
	internal required string? ClipboardCurrent { get; init; }
	internal required string? ClipboardCopied { get; init; }
	internal required ClipFilter ClipboardFilter { get; init; }
	internal required IReadOnlyList<NoticeEntry> Notices { get; init; }
	internal required float NoticesScroll { get; init; }
	internal required IReadOnlyDictionary<string, int> NoticeFronts { get; init; }
	internal required IReadOnlySet<string> NoticeExpanded { get; init; }
	internal required NoticeEntry? SelectedNotice { get; init; }
	internal required IReadOnlyList<CalendarEvent> Events { get; init; }
	internal required WeatherSnapshot Weather { get; init; }
	internal required RemindersState Reminders { get; init; }
	internal required StatsSnapshot Stats { get; init; }
	internal required IReadOnlyList<WidgetTiles> Widgets { get; init; }
	internal required float? Fps { get; init; }
	internal required FrameTimeGraph? FrameTimes { get; init; }
	internal required OverlayItem OverlayItems { get; init; }
	internal required CallState Call { get; init; }
	internal required bool RecordingActive { get; init; }
	internal required double RecordingStartedSeconds { get; init; }
	internal required IReadOnlyList<Quote> Ticker { get; init; }
	internal required PriceTicker? PriceTicker { get; init; }
	internal required IReadOnlyList<Tile> Tiles { get; init; }
	internal required PhoneShareState Phone { get; init; }
	internal required ControlsState Controls { get; init; }
	internal required IReadOnlyList<DownloadProgress> Downloads { get; init; }
	internal required bool DownloadsActive { get; init; }
	internal required IReadOnlyList<TaskWindow>? TaskbarWindows { get; init; }
	internal required IReadOnlyList<ExportProgress> Exports { get; init; }
	internal required PrivacySnapshot Privacy { get; init; }
	internal required IReadOnlyList<SensorUse>? PrivacyApps { get; init; }
	internal required CameraFrame? CameraFrame { get; init; }
	internal required CameraState CameraState { get; init; }
	internal required bool CallPreview { get; init; }
	internal required DevicePickerState Picker { get; init; }
	internal required ControlListKind ControlListKind { get; init; }
	internal required IReadOnlyList<ControlListRow> ControlListRows { get; init; }
	internal required string ControlListMessage { get; init; }
	internal required float ControlListScroll { get; init; }
	internal required AgentsPanelState Agents { get; init; }
	internal required WidgetExtras Extras { get; init; }
	internal required ShelfSelection ShelfSelect { get; init; }
	internal required ProxySnapshot? Proxy { get; init; }
	internal required bool ProxyListOpen { get; init; }
	internal required int ProxyScroll { get; init; }
}
