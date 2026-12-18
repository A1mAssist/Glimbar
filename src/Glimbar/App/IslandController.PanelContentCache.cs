using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.App.Features.Connectivity;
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

namespace Glimbar.App;

internal sealed partial class IslandController
{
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

	private bool _panelWidgetExtrasValid;
	private AppSettings? _panelWidgetExtrasSettings;
	private TimeSpan _panelWidgetExtrasOffset;
	private SKImage? _panelWidgetExtrasPhoto;
	private string _panelWidgetExtrasPhotoStatus = "";
	private IReadOnlyList<BluetoothDeviceInfo>? _panelWidgetExtrasDevices;
	private RatesSnapshot? _panelWidgetExtrasRates;
	private IReadOnlyList<SiteStatus>? _panelWidgetExtrasSites;
	private PingStats? _panelWidgetExtrasPing;
	private string _panelWidgetExtrasPingHost = "";
	private AppTimeLog? _panelWidgetExtrasScreen;
	private WidgetExtras _panelWidgetExtras;
	private AppSettings? _panelCountdownSettings;
	private DateOnly? _panelCountdownDate;

	private bool _panelLauncherValid;
	private IReadOnlyList<LaunchSlot>? _panelLauncherSlots;
	private bool _panelLauncherRecording;
	private bool _panelLauncherRecordingSupported;
	private Func<CaptureKind, IReadOnlyList<CaptureItem>>? _panelLauncherCaptures;
	private Func<string, SKImage?>? _panelLauncherThumbnail;
	private LauncherState _panelLauncher;

	private void EnsurePanelClipboardSnapshot()
	{
		if (!_panelClipboardSnapshotSubscribed)
		{
			_panelClipboardSnapshotSubscribed = true;
			_clipboardHistoryStore.HistoryChanged += MarkPanelClipboardSnapshotStale;
		}
		var source = GetVisibleClipboardEntries();
		bool stale = Interlocked.Exchange(ref _panelClipboardSnapshotStale, 0) != 0;
		if (stale || _clipboardEntries.Count != source.Count)
			_clipboardEntries = SnapshotItems(source, _clipboardEntries);
	}

	private void MarkPanelClipboardSnapshotStale() => Volatile.Write(ref _panelClipboardSnapshotStale, 1);

	private IReadOnlyList<CalendarEvent> GetPanelCalendarEvents(DateTimeOffset now)
	{
		if (_demo.Mode == "devices")
		{
			_panelCalendarSource = null;
			_calendarEvents = AudioCoordinator.CreateDemoCalendarEvents();
			return _calendarEvents;
		}

		var source = _calendarSubscriptionService.GetEvents();
		if (!ReferenceEquals(source, _panelCalendarSource) || now < _panelCalendarComputedAt || now >= _panelCalendarNextChangeAt)
		{
			_panelCalendarSource = source;
			_panelCalendarComputedAt = now;
			_calendarEvents = _calendarSubscriptionService.GetUpcomingEvents(now, 2, _calendarEvents);
			_panelCalendarNextChangeAt = NextCalendarBoundary(_calendarEvents, now);
		}
		return _calendarEvents;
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

	private string GetPanelCalendarStatus()
	{
		int key = _settings.CalendarIcsUrl.Length == 0 ? 0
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

	private string GetPanelTickerStatus(IReadOnlyList<Quote> quotes)
	{
		if (_priceTicker is null || !_priceTicker.HasSymbols() || quotes.Count != 0)
			return "";

		string status = _priceTicker.GetStatusMessage();
		string key = status.Length > 0 ? status : "Loading prices";
		var language = GlimbarLocalization.CurrentLanguage;
		if (ReferenceEquals(_panelTicker, _priceTicker) && _panelTickerKey == key
			&& ReferenceEquals(_panelTickerLanguage, language))
			return _panelTickerText;

		_panelTicker = _priceTicker;
		_panelTickerKey = key;
		_panelTickerLanguage = language;
		_panelTickerText = GlimbarLocalization.Translate(key);
		return _panelTickerText;
	}

	private IdleShow GetPanelIdleShow(double nowSeconds)
	{
		AppSettings settings = _settings;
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

	private ControlListState GetPanelControlListState()
	{
		if (_controlList.Kind == ControlListKind.None)
			return ControlListState.Empty;

		IReadOnlyList<ControlListRow> rows = _controlList.DisplayRows;
		string message = _controlList.Message;
		float scroll = _controlList.Scroll;
		var language = GlimbarLocalization.CurrentLanguage;
		if (_panelControlListStateValid && _panelControlListStateKind == _controlList.Kind
			&& ReferenceEquals(_panelControlListStateRows, rows)
			&& _panelControlListStateMessage == message
			&& _panelControlListStateScroll == scroll
			&& ReferenceEquals(_panelControlListStateLanguage, language))
			return _panelControlListState;

		if (_panelControlListLabelsKind != _controlList.Kind || !ReferenceEquals(_panelControlListLabelsLanguage, language))
		{
			_panelControlListLabelsKind = _controlList.Kind;
			_panelControlListLabelsLanguage = language;
			_panelControlListTitle = GlimbarLocalization.Translate(_controlList.Kind switch
			{
				ControlListKind.WiFi => "Wi-Fi",
				ControlListKind.Bluetooth => "Bluetooth",
				ControlListKind.NightLight => "Night light",
				_ => "Power plan",
			});
			_panelControlListLink = GlimbarLocalization.Translate("Windows settings");
		}

		_panelControlListState = new ControlListState(_controlList.Kind, _panelControlListTitle, rows, message,
			_panelControlListLink, scroll);
		_panelControlListStateKind = _controlList.Kind;
		_panelControlListStateRows = rows;
		_panelControlListStateMessage = message;
		_panelControlListStateScroll = scroll;
		_panelControlListStateLanguage = language;
		_panelControlListStateValid = true;
		return _panelControlListState;
	}

	private float? GetPanelTaskProgress(IReadOnlyList<TaskWindow>? windows)
	{
		if (!_panelTaskProgressValid || !ReferenceEquals(windows, _panelTaskProgressWindows))
		{
			_panelTaskProgressWindows = windows;
			_panelTaskProgress = TaskProgressEstimator.Estimate(windows);
			_panelTaskProgressValid = true;
		}
		return _panelTaskProgress;
	}

	private DateOnly? GetPanelCountdownDate(AppSettings settings)
	{
		if (!ReferenceEquals(settings, _panelCountdownSettings))
		{
			_panelCountdownSettings = settings;
			_panelCountdownDate = IsoDate.TryParse(settings.CountdownDate);
		}
		return _panelCountdownDate;
	}

	private LauncherState GetPanelLauncherState()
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
}
