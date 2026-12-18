using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Demo;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Integrations;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelContentCache
{
	private readonly ClipboardHistoryStore _clipboardHistoryStore;
	private readonly CalendarSubscriptionService _calendarSubscriptionService;
	private readonly ShelfThumbnailCache _shelfThumbnailCache;
	private readonly PinnedAppLauncher _pinnedAppLauncher;
	private readonly ScreenRecorder _screenRecorder;
	private readonly CaptureLibraryWatcher _captureLibraryWatcher;
	private readonly Func<IReadOnlyList<CalendarEvent>> _createDemoCalendarEvents;
	private readonly StickyValue _stickyValue = new StickyValue();

	// ClipboardHistoryStore mutates its list in place; HistoryChanged is the cheap
	// invalidation signal that avoids comparing every entry on each rendered frame.
	private bool _panelClipboardSnapshotSubscribed;
	private int _panelClipboardSnapshotStale = 1;

	private IReadOnlyList<CalendarEvent>? _panelCalendarSource;
	private DateTimeOffset _panelCalendarComputedAt;
	private DateTimeOffset _panelCalendarNextChangeAt = DateTimeOffset.MaxValue;

	private int _panelCalendarStatusKey = -1;
	private GlimbarLocalization.Language? _panelCalendarStatusLanguage;
	private string _panelCalendarStatus = "";

	private PriceTicker? _panelTicker;
	private string _panelTickerKey = "";
	private GlimbarLocalization.Language? _panelTickerLanguage;
	private string _panelTickerText = "";

	private AppSettings? _panelIdleSettings;
	private IdleFaceKind _panelIdleFace;
	private PetKind _panelIdlePet;
	private string _panelIdlePetName = "";
	private string _panelIdlePetColor = "classic";

	private ControlListKind _panelControlListLabelsKind;
	private GlimbarLocalization.Language? _panelControlListLabelsLanguage;
	private string _panelControlListTitle = "";
	private string _panelControlListLink = "";
	private bool _panelControlListStateValid;
	private ControlListKind _panelControlListStateKind;
	private IReadOnlyList<ControlListRow>? _panelControlListStateRows;
	private string _panelControlListStateMessage = "";
	private float _panelControlListStateScroll;
	private GlimbarLocalization.Language? _panelControlListStateLanguage;
	private ControlListState _panelControlListState;

	private IReadOnlyList<TaskWindow>? _panelTaskProgressWindows;
	private float? _panelTaskProgress;
	private bool _panelTaskProgressValid;

	private AppSettings? _panelCountdownSettings;
	private DateOnly? _panelCountdownDate;

	private bool _panelLauncherValid;
	private IReadOnlyList<LaunchSlot>? _panelLauncherSlots;
	private bool _panelLauncherRecording;
	private bool _panelLauncherRecordingSupported;
	private Func<CaptureKind, IReadOnlyList<CaptureItem>>? _panelLauncherCaptures;
	private Func<string, SKImage?>? _panelLauncherThumbnail;
	private LauncherState _panelLauncher;

	private Func<CaptureKind, IReadOnlyList<CaptureItem>>? _captureItems;
	private Func<string, SKImage?>? _captureThumbnail;
	private Func<string, SKImage?>? _shelfThumbnail;

	internal PanelContentCache(
		ClipboardHistoryStore clipboardHistoryStore,
		CalendarSubscriptionService calendarSubscriptionService,
		ShelfThumbnailCache shelfThumbnailCache,
		PinnedAppLauncher pinnedAppLauncher,
		ScreenRecorder screenRecorder,
		CaptureLibraryWatcher captureLibraryWatcher,
		Func<IReadOnlyList<CalendarEvent>> createDemoCalendarEvents)
	{
		_clipboardHistoryStore = clipboardHistoryStore;
		_calendarSubscriptionService = calendarSubscriptionService;
		_shelfThumbnailCache = shelfThumbnailCache;
		_pinnedAppLauncher = pinnedAppLauncher;
		_screenRecorder = screenRecorder;
		_captureLibraryWatcher = captureLibraryWatcher;
		_createDemoCalendarEvents = createDemoCalendarEvents;
	}

	internal IReadOnlyList<ClipboardEntry> EnsureClipboardSnapshot(IReadOnlyList<ClipboardEntry> source, IReadOnlyList<ClipboardEntry> previous)
	{
		if (!_panelClipboardSnapshotSubscribed)
		{
			_panelClipboardSnapshotSubscribed = true;
			_clipboardHistoryStore.HistoryChanged += MarkPanelClipboardSnapshotStale;
		}
		bool stale = Interlocked.Exchange(ref _panelClipboardSnapshotStale, 0) != 0;
		if (stale || previous.Count != source.Count)
			return SnapshotItems(source, previous);
		return previous;
	}

	private void MarkPanelClipboardSnapshotStale() => Volatile.Write(ref _panelClipboardSnapshotStale, 1);

	internal IReadOnlyList<CalendarEvent> GetCalendarEvents(DateTimeOffset now, string? demoMode, IReadOnlyList<CalendarEvent> previous)
	{
		if (demoMode == "devices")
		{
			_panelCalendarSource = null;
			return _createDemoCalendarEvents();
		}

		var source = _calendarSubscriptionService.GetEvents();
		if (!ReferenceEquals(source, _panelCalendarSource) || now < _panelCalendarComputedAt || now >= _panelCalendarNextChangeAt)
		{
			_panelCalendarSource = source;
			_panelCalendarComputedAt = now;
			previous = _calendarSubscriptionService.GetUpcomingEvents(now, 2, previous);
			_panelCalendarNextChangeAt = NextCalendarBoundary(previous, now);
		}
		return previous;
	}

	private static DateTimeOffset NextCalendarBoundary(IReadOnlyList<CalendarEvent> source, DateTimeOffset now)
	{
		DateTimeOffset next = DateTimeOffset.MaxValue;
		for (int index = 0; index < source.Count; index++)
		{
			DateTimeOffset end = source[index].End;
			if (end > now && end < next)
				next = end;
		}
		return next;
	}

	private string GetCalendarStatus(string icsUrl)
	{
		int key = icsUrl.Length == 0 ? 0
			: _calendarSubscriptionService.GetLastError().Length > 0 ? 1 : 2;
		var language = GlimbarLocalization.CurrentLanguage;
		if (_panelCalendarStatusKey == key && ReferenceEquals(_panelCalendarStatusLanguage, language))
			return _panelCalendarStatus;

		_panelCalendarStatusKey = key;
		_panelCalendarStatusLanguage = language;
		_panelCalendarStatus = GlimbarLocalization.Translate(key switch
		{
			0 => "Add an .ics link in settings",
			1 => "Calendar unavailable",
			_ => "No upcoming events",
		});
		return _panelCalendarStatus;
	}

	private string GetTickerStatus(PriceTicker? priceTicker, IReadOnlyList<Quote> quotes)
	{
		if (priceTicker is null || !priceTicker.HasSymbols() || quotes.Count != 0)
			return "";

		string status = priceTicker.GetStatusMessage();
		string key = status.Length > 0 ? status : "Loading prices";
		var language = GlimbarLocalization.CurrentLanguage;
		if (ReferenceEquals(_panelTicker, priceTicker) && _panelTickerKey == key
			&& ReferenceEquals(_panelTickerLanguage, language))
			return _panelTickerText;

		_panelTicker = priceTicker;
		_panelTickerKey = key;
		_panelTickerLanguage = language;
		_panelTickerText = GlimbarLocalization.Translate(key);
		return _panelTickerText;
	}

	private IdleShow GetIdleShow(AppSettings settings)
	{
		if (!ReferenceEquals(settings, _panelIdleSettings))
		{
			_panelIdleSettings = settings;
			_panelIdleFace = IdleFaceCatalog.ParseFaceKind(settings.IdleShows);
			_panelIdlePet = IdleFaceCatalog.ParsePetKind(settings.IdlePet);
			_panelIdlePetName = PetCatalog.NormalizeName(settings.IdlePetName);
			_panelIdlePetColor = PetCatalog.NormalizeColorKey(settings.IdlePetColor);
		}
		return new IdleShow(_panelIdleFace, _panelIdlePet, default, _panelIdlePetName, _panelIdlePetColor);
	}

	private ControlListState GetControlListState(ControlListKind kind, IReadOnlyList<ControlListRow> rows, string message, float scroll)
	{
		if (kind == ControlListKind.None)
			return ControlListState.Empty;

		var language = GlimbarLocalization.CurrentLanguage;
		if (_panelControlListStateValid && _panelControlListStateKind == kind
			&& ReferenceEquals(_panelControlListStateRows, rows)
			&& _panelControlListStateMessage == message
			&& _panelControlListStateScroll == scroll
			&& ReferenceEquals(_panelControlListStateLanguage, language))
			return _panelControlListState;

		if (_panelControlListLabelsKind != kind || !ReferenceEquals(_panelControlListLabelsLanguage, language))
		{
			_panelControlListLabelsKind = kind;
			_panelControlListLabelsLanguage = language;
			_panelControlListTitle = GlimbarLocalization.Translate(kind switch
			{
				ControlListKind.WiFi => "Wi-Fi",
				ControlListKind.Bluetooth => "Bluetooth",
				ControlListKind.NightLight => "Night light",
				_ => "Power plan",
			});
			_panelControlListLink = GlimbarLocalization.Translate("Windows settings");
		}

		_panelControlListState = new ControlListState(kind, _panelControlListTitle, rows, message,
			_panelControlListLink, scroll);
		_panelControlListStateKind = kind;
		_panelControlListStateRows = rows;
		_panelControlListStateMessage = message;
		_panelControlListStateScroll = scroll;
		_panelControlListStateLanguage = language;
		_panelControlListStateValid = true;
		return _panelControlListState;
	}

	private float? GetTaskProgress(IReadOnlyList<TaskWindow>? windows)
	{
		if (!_panelTaskProgressValid || !ReferenceEquals(windows, _panelTaskProgressWindows))
		{
			_panelTaskProgressWindows = windows;
			_panelTaskProgress = TaskProgressEstimator.Estimate(windows);
			_panelTaskProgressValid = true;
		}
		return _panelTaskProgress;
	}

	internal DateOnly? GetCountdownDate(AppSettings settings)
	{
		if (!ReferenceEquals(settings, _panelCountdownSettings))
		{
			_panelCountdownSettings = settings;
			_panelCountdownDate = IsoDate.TryParse(settings.CountdownDate);
		}
		return _panelCountdownDate;
	}

	private LauncherState GetLauncherState()
	{
		var slots = _pinnedAppLauncher.Slots;
		bool recording = _screenRecorder.IsRecording();
		bool supported = ScreenRecorder.IsCaptureSupported();
		var captures = _captureItems ??= _captureLibraryWatcher.GetCaptures;
		var thumbnail = _captureThumbnail ??= _captureLibraryWatcher.GetOrQueueThumbnail;
		if (_panelLauncherValid && ReferenceEquals(slots, _panelLauncherSlots)
			&& recording == _panelLauncherRecording && supported == _panelLauncherRecordingSupported
			&& ReferenceEquals(captures, _panelLauncherCaptures) && ReferenceEquals(thumbnail, _panelLauncherThumbnail))
			return _panelLauncher;

		_panelLauncher = new LauncherState(slots, recording, supported, captures, thumbnail);
		_panelLauncherValid = true;
		_panelLauncherSlots = slots;
		_panelLauncherRecording = recording;
		_panelLauncherRecordingSupported = supported;
		_panelLauncherCaptures = captures;
		_panelLauncherThumbnail = thumbnail;
		return _panelLauncher;
	}

	private float? GetDownloadFraction(double nowSeconds, bool active, IReadOnlyList<TaskWindow>? taskbarWindows)
	{
		float? progress = active ? GetTaskProgress(taskbarWindows) : null;
		return _stickyValue.Update(progress, active, nowSeconds);
	}

	internal PanelContent Build(in PanelContentInputs inputs)
	{
		var controls = inputs.Controls;
		return new PanelContent(
			Shelf: inputs.ShelfItems,
			ShelfDragOver: inputs.ShelfDragOver,
			Clipboard: inputs.ClipboardEntries,
			ClipboardScroll: inputs.ClipboardScroll,
			ClipboardCurrent: inputs.ClipboardCurrent,
			ClipboardCopied: inputs.ClipboardCopied,
			Notices: inputs.Notices,
			NoticesScroll: inputs.NoticesScroll,
			ShelfTabAvailable: inputs.Settings.ShelfEnabled,
			PhoneTabAvailable: inputs.Settings.PhoneShare,
			Timer: inputs.Timer,
			TimerNow: inputs.NowSeconds,
			Events: inputs.Events,
			CalendarStatus: GetCalendarStatus(inputs.Settings.CalendarIcsUrl),
			Weather: inputs.Weather,
			Reminders: inputs.Reminders,
			Stats: inputs.Stats,
			Widgets: inputs.Widgets,
			Fps: inputs.Fps,
			OverlayItems: inputs.OverlayItems,
			Call: inputs.Call,
			Recording: inputs.RecordingActive ? new RecordingActivity(true, inputs.RecordingStartedSeconds) : RecordingActivity.Empty,
			Ticker: inputs.Ticker,
			TickerStatus: GetTickerStatus(inputs.PriceTicker, inputs.Ticker),
			Tiles: inputs.Tiles,
			Phone: inputs.Phone,
			Controls: controls,
			Launcher: GetLauncherState(),
			Downloads: inputs.Downloads,
			Exports: inputs.Exports,
			Privacy: inputs.Settings.ShowPrivacyIndicator ? inputs.Privacy : PrivacySnapshot.None,
			CameraFrame: inputs.CameraFrame,
			CameraState: inputs.CameraState,
			CallPreview: inputs.CallPreview,
			OutputName: controls.OutputName,
			InputName: controls.InputName,
			Picker: inputs.Picker,
			ControlList: GetControlListState(inputs.ControlListKind, inputs.ControlListRows, inputs.ControlListMessage, inputs.ControlListScroll),
			Agents: inputs.Agents,
			ShelfThumbnail: _shelfThumbnail ??= _shelfThumbnailCache.GetOrRequest,
			ShelfScroll: Math.Clamp(inputs.ShelfScroll, 0f, Math.Max(0, inputs.ShelfItems.Count - 1)),
			ClipboardFilter: inputs.ClipboardFilter,
			Snippets: inputs.DemoMode == "clipboard" && inputs.Settings.Snippets.Count == 0 ? DemoCoordinator.Snippets : inputs.Settings.Snippets,
			Extras: inputs.Extras,
			NoticeOpen: inputs.SelectedNotice,
			PrivacyApps: inputs.Settings.ShowPrivacyIndicator ? inputs.PrivacyApps : null,
			Idle: GetIdleShow(inputs.Settings),
			ShelfSelect: inputs.ShelfSelect,
			NoticeFronts: inputs.NoticeFronts,
			NoticeExpanded: inputs.NoticeExpanded,
			FrameTimes: inputs.FrameTimes,
			DownloadFraction: GetDownloadFraction(inputs.NowSeconds, inputs.DownloadsActive, inputs.TaskbarWindows),
			Proxy: inputs.Proxy,
			ProxyListOpen: inputs.ProxyListOpen,
			ProxyScroll: inputs.ProxyScroll);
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
