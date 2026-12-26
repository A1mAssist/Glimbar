using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Settings;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Widgets;

internal sealed class WidgetCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Action<Action> _postToMainThread;
  private readonly SettingsCoordinator _settingsCoordinator;
  private readonly FocusTimerCoordinator _focusCoordinator;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly WidgetWindowManager _widgets;
	private readonly TodoEditorService _todoEditor;
	private readonly TextEditorService _textEditor;
	private readonly CalculatorService _calculator;
	private readonly CurrencyRateService _currencyRateService;
	private readonly WebsiteWidgetService _websiteWidgetService;
	private readonly ConnectivityMonitor _connectivityMonitor;
	private readonly ScreenTimeTracker _screenTimeTracker;
	private readonly DeviceConnectivityCoordinator _connectivity;
  private readonly MediaCoordinator _media;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private PanelSnapshotCoordinator _panelSnapshot = null!;
	private BackgroundServicesCoordinator _backgroundServices = null!;

	private readonly ConcurrentQueue<string> _desktopWidgetInvalidationQueue = new ConcurrentQueue<string>();
	private readonly WidgetCityCache _widgetCities = new WidgetCityCache();
	private readonly WidgetSelectionCache _widgetSelection;
	private PhotoFolderLoader? _photoFolderLoader;
	private WidgetTiles? _activeWidgetServices;

	private bool _panelWidgetExtrasValid;
	private AppSettings? _panelWidgetExtrasSettings;
	private TimeSpan _panelWidgetExtrasOffset;
	private SkiaSharp.SKImage? _panelWidgetExtrasPhoto;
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

	internal WidgetCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> postToMainThread,
    SettingsCoordinator settingsCoordinator,
    FocusTimerCoordinator focus,
		Stopwatch uptimeStopwatch,
		WidgetWindowManager widgets,
		TodoEditorService todoEditor,
		TextEditorService textEditor,
		CalculatorService calculator,
		CurrencyRateService currencyRateService,
		WebsiteWidgetService websiteWidgetService,
		ConnectivityMonitor connectivityMonitor,
		ScreenTimeTracker screenTimeTracker,
		DeviceConnectivityCoordinator connectivity,
    MediaCoordinator media)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
    _settingsCoordinator = settingsCoordinator;
    _focusCoordinator = focus;
		_uptimeStopwatch = uptimeStopwatch;
		_widgets = widgets;
		_todoEditor = todoEditor;
		_textEditor = textEditor;
		_calculator = calculator;
		_currencyRateService = currencyRateService;
		_websiteWidgetService = websiteWidgetService;
		_connectivityMonitor = connectivityMonitor;
		_screenTimeTracker = screenTimeTracker;
		_connectivity = connectivity;
    _media = media;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw,
		PanelSnapshotCoordinator panelSnapshot, BackgroundServicesCoordinator backgroundServices)
	{
		_display = display;
		_redraw = redraw;
		_panelSnapshot = panelSnapshot;
		_backgroundServices = backgroundServices;
	}

	internal float GetWidgetTileScale(IslandWindow window)
	{
		return VolumeScale.ToPercent(window.Scale, Math.Clamp(_settingsStore.Current.Size, 70, 150));
	}

	internal float GetWidgetPixelScale(string widgetName)
	{
		if (!_widgets.TryGetTileOrigin(widgetName, out (int, int) origin))
			return GetWidgetTileScale(_islandWindows[0]);
		nint monitorHandle = Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = origin.Item1 + 1,
			Y = origin.Item2 + 1
		}, 2u);
		return VolumeScale.NormalizeVolume((monitorHandle != 0 && Win32NativeApi.GetDpiForMonitor(monitorHandle, 0, out uint dpiX, out _) == 0) ? dpiX : 0u);
	}

	private PhotoFolderLoader PhotoFolderLoader => _photoFolderLoader ??= new PhotoFolderLoader(callback =>
	{
		_postToMainThread(() =>
		{
			callback();
			_redraw.Request();
			InvalidateWidgetTileCache(WidgetTiles.Photos);
		});
	});

	internal void LoadPhotoIfDue() => PhotoFolderLoader.LoadNextPhotoIfDue(true, _settingsStore.Current.PhotosFolder);

	internal IReadOnlyList<WidgetTiles> GetEnabledWidgetTiles(AppSettings settings) => _widgetSelection.Resolve(settings).Tiles;

	internal bool IsWidgetEnabled(AppSettings settings, WidgetTiles tile)
	{
		if ((_widgetSelection.Resolve(settings).Flags & tile) != 0) return true;
		foreach (var widget in settings.DesktopWidgets)
		{
			string name = NameTagStripper.StripTag(widget.Tile);
			if (Enum.TryParse(name, out WidgetTiles parsed) && (parsed & tile) != 0 && Enum.GetName(parsed) == name) return true;
		}
		return false;
	}

	internal bool HasWeatherOrIdleFace(AppSettings settings) =>
		IsWidgetEnabled(settings, WidgetTiles.Weather | WidgetTiles.PlainWeather | WidgetTiles.Air | WidgetTiles.Sun) ||
		IdleFaceCatalog.IsWeatherFace(IdleFaceCatalog.ParseFaceKind(settings.IdleShows));

	internal bool IsWidgetPanelVisible()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded
				&& window.PanelController.CurrentPanel == CardPanel.Widgets)
				return true;
		}
		return false;
	}

	internal bool IsWidgetPanelVisibleFor(WidgetTiles tile) =>
		IsWidgetPanelVisible() && (_widgetSelection.Resolve(_settingsStore.Current).Flags & tile) != 0;

	internal bool HasLiveWidgetPanel() => IsWidgetPanelVisible() &&
		(_widgetSelection.Resolve(_settingsStore.Current).Flags & (WidgetTiles.Website | WidgetTiles.Ping |
			WidgetTiles.PlayTime | WidgetTiles.ScreenTime | WidgetTiles.Progress)) != 0;

	private void RefreshWidgetServiceStates(WidgetTiles services)
	{
		if (_activeWidgetServices != services)
		{
			_connectivityMonitor.IsEnabled = (services & WidgetTiles.Ping) != 0;
			_websiteWidgetService.SetEnabled((services & WidgetTiles.Website) != 0);
			_currencyRateService.SetEnabled((services & WidgetTiles.Currency) != 0);
			_activeWidgetServices = services;
		}
		if ((services & (WidgetTiles.ScreenTime | WidgetTiles.PlayTime)) != 0 && _islandWindows.Count > 0)
		{
			if (!_screenTimeTracker.IsSampleDue())
				return;
			ForegroundWindowWatcher foregroundWatcher = IslandWindow.ForegroundWatcher;
			bool gameActive = foregroundWatcher.ForegroundIsGame || IslandWindow.IsFullscreenOrGame;
			if (!gameActive)
			{
				foreach (IslandWindow islandWindow in _islandWindows)
				{
					if (islandWindow.ForegroundWatcher.ForegroundIsGame)
					{
						gameActive = true;
						break;
					}
				}
			}
			if (!gameActive)
				gameActive = GameProcessDetector.IsGameProcess(foregroundWatcher.ForegroundPid, foregroundWatcher.ForegroundProcessName);
      _screenTimeTracker.SampleForegroundApp(foregroundWatcher.ForegroundProcessName, foregroundWatcher.ForegroundPid, gameActive, _media.Session.Snapshot.IsPlaying);
		}
		else
		{
			_screenTimeTracker.ResetSampleTime();
		}
	}

	private IslandWindow IslandWindow => _islandWindows[0];

	private IReadOnlyList<BluetoothDeviceInfo> CollectBluetoothDevices() => _connectivity.GetBatteryDevices();

	internal WidgetExtras BuildWidgetExtras(DateTimeOffset now)
	{
		AppSettings settings = _settingsStore.Current;
		TimeSpan offset = now.Offset;
		PhotoFolderLoader? photoLoader = _photoFolderLoader;
		var photo = photoLoader?.CurrentPhoto;
		string photoStatus = photoLoader?.PhotoStatus ?? "";
		var devices = CollectBluetoothDevices();
		var rates = _currencyRateService.Snapshot;
		var sites = _websiteWidgetService.GetSiteStatuses();
		var ping = _connectivityMonitor.PingStats;
		string pingHost = _connectivityMonitor.Host;
		var screen = _screenTimeTracker.AppTimeLog;
		if (_panelWidgetExtrasValid && ReferenceEquals(settings, _panelWidgetExtrasSettings)
			&& offset == _panelWidgetExtrasOffset && ReferenceEquals(photo, _panelWidgetExtrasPhoto)
			&& photoStatus == _panelWidgetExtrasPhotoStatus && ReferenceEquals(devices, _panelWidgetExtrasDevices)
			&& ReferenceEquals(rates, _panelWidgetExtrasRates) && ReferenceEquals(sites, _panelWidgetExtrasSites)
			&& ReferenceEquals(ping, _panelWidgetExtrasPing) && pingHost == _panelWidgetExtrasPingHost
			&& ReferenceEquals(screen, _panelWidgetExtrasScreen))
			return _panelWidgetExtras;

		var (city, cities) = _widgetCities.Resolve(settings.WorldClockCity, settings.WorldClockCity2,
			settings.WorldClockCity3, offset);
		_panelWidgetExtras = new WidgetExtras(
			Todos: settings.Todos,
			City: city,
			Photo: photo,
			PhotoStatus: photoStatus,
			Devices: devices,
			Note: settings.NoteText,
			CountdownTitle: settings.CountdownTitle,
			CountdownDate: GetPanelCountdownDate(settings),
			CalcLine: settings.CalcLine,
			CalcAnswer: settings.CalcAnswer,
			Rates: rates,
			Sites: sites,
			Ping: ping,
			PingHost: pingHost,
			Screen: screen,
			Cities: cities,
			Words: settings.TextWidgetText,
			ClockStyle: settings.ClockStyle);
		_panelWidgetExtrasValid = true;
		_panelWidgetExtrasSettings = settings;
		_panelWidgetExtrasOffset = offset;
		_panelWidgetExtrasPhoto = photo;
		_panelWidgetExtrasPhotoStatus = photoStatus;
		_panelWidgetExtrasDevices = devices;
		_panelWidgetExtrasRates = rates;
		_panelWidgetExtrasSites = sites;
		_panelWidgetExtrasPing = ping;
		_panelWidgetExtrasPingHost = pingHost;
		_panelWidgetExtrasScreen = screen;
		return _panelWidgetExtras;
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

	internal void RefreshWidgetPanel(WidgetTiles desktopConfigured, WidgetTiles desktopVisible)
	{
		bool widgetPanelVisible = IsWidgetPanelVisible();
		_backgroundServices.SetPriceTickerPanelVisible(widgetPanelVisible);
		var selected = _widgetSelection.Resolve(_settingsStore.Current).Flags;
		var services = WidgetServices(selected, widgetPanelVisible, desktopConfigured,
			desktopVisible, _calculator.IsOpen);
		RefreshWidgetServiceStates(services);
		if ((services & WidgetTiles.Photos) != 0)
			LoadPhotoIfDue();
	}

	internal static WidgetTiles WidgetServices(WidgetTiles selected, bool panelVisible, WidgetTiles desktop,
		WidgetTiles visibleDesktop, bool calculatorOpen)
	{
		var visible = visibleDesktop | (panelVisible ? selected : WidgetTiles.None);
		return ((selected | desktop) & (WidgetTiles.Website | WidgetTiles.Currency | WidgetTiles.ScreenTime | WidgetTiles.PlayTime)) |
			(visible & (WidgetTiles.Ping | WidgetTiles.Photos)) | (calculatorOpen ? WidgetTiles.Currency : WidgetTiles.None);
	}

	internal void HandleClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.TodoToggle:
				ToggleTodoCompletion(hit.Index);
				break;
			case IslandHit.TodoAdd:
				ShowTodoListEditor();
				break;
			case IslandHit.PhotoOpen:
				OpenPhotoFolder();
				break;
			case IslandHit.NoteOpen:
				ShowNoteEditor();
				break;
			case IslandHit.TextWidgetEdit:
				ShowDesktopWidgetLabelEditor(null);
				break;
			case IslandHit.CalcOpen:
				ShowCalculatorEditor();
				break;
			case IslandHit.SiteOpen:
				OpenSiteStatus(hit.Index);
				break;
		}
	}

	internal void HandleTimerClick(IslandHit kind)
	{
		switch (kind)
		{
			case IslandHit.TimerToggle:
        _focusCoordinator.Toggle();
				break;
			case IslandHit.TimerReset:
        _focusCoordinator.Timer.Reset();
				_display.ForEachCardPanel(panel => panel.SetFocusTimerActive(false));
				InvalidateWidgetTileCache(WidgetTiles.Timer);
				break;
			case IslandHit.TimerShorter:
			case IslandHit.TimerLonger:
				AdjustFocusDuration(roundUp: kind == IslandHit.TimerLonger);
				break;
		}
	}

	private void AdjustFocusDuration(bool roundUp)
	{
    if (_focusCoordinator.Timer.IsActive())
			return;

    int minutes = FocusTimer.RoundMinutes(_focusCoordinator.Timer.FocusSeconds / 60, roundUp);
    _focusCoordinator.Timer.FocusSeconds = minutes * 60;
		InvalidateWidgetTileCache(WidgetTiles.Timer);
		_settingsStore.QueueEdit(settings => settings with { FocusMinutes = minutes });
	}

	internal Task<TilePicture?> RenderWidgetTileAsync(WidgetTiles tile)
	{
		var preview = new TaskCompletionSource<TilePicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_postToMainThread(() =>
		{
			try
			{
				IslandWindow window = IslandWindow;
				if (tile == WidgetTiles.Photos)
					LoadPhotoIfDue();
				preview.SetResult(window.Renderer.RenderWidgetPicture(tile, _panelSnapshot.Build(_uptimeStopwatch.Elapsed.TotalSeconds),
					DateTimeOffset.Now, GetWidgetTileScale(window)));
			}
			catch (Exception exception)
			{
				AppLogger.Log("Widget preview: " + exception.Message);
				preview.SetResult(null);
			}
		});
		return preview.Task;
	}

	internal void ShowDesktopWidgetLabelEditor(string? widgetName)
	{
		_textEditor.ShowSingleLineTextEditor(_settingsStore.Current, () => GetDesktopWidgetLabel(widgetName), text =>
		{
			string label = LabelTextNormalizer.Normalize(text);
			_settingsStore.QueueEdit(current => current with
			{
				TextWidgetText = label,
				DesktopWidgets = widgetName is null ? current.DesktopWidgets : current.DesktopWidgets
					.Select(widget => widget.Tile == widgetName ? widget with { Text = label } : widget)
					.ToList().AsReadOnly()
			});
			InvalidateIsland();
		});
	}

	private string GetDesktopWidgetLabel(string? widgetName)
	{
		var widget = widgetName is null ? null : _settingsStore.Current.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		return LabelTextNormalizer.NormalizeOrFallback(widget?.Text, _settingsStore.Current.TextWidgetText);
	}

	private void ToggleTodoCompletion(int displayedIndex)
	{
		var displayed = TodoListOperations.SortDoneLast(_settingsStore.Current.Todos);
		if (displayedIndex < 0 || displayedIndex >= displayed.Count) return;

		// The list can be reordered before the queued edit runs.
		string todoId = displayed[displayedIndex].Id;
		MutateTodoList(todos => TodoListOperations.ToggleDone(todos, todoId));
	}

	private void ShowTodoListEditor()
	{
		_todoEditor.ShowTodoEditor(_settingsStore.Current, () => _settingsStore.Current.Todos, MutateTodoList);
	}

	internal event Action<double>? TodoCompleted;

	private void MutateTodoList(Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>> mutate)
	{
		_settingsStore.QueueEdit(current =>
		{
			var todos = mutate(current.Todos);
			if (todos.Any(item => item.Done && current.Todos.Any(old => old.Id == item.Id && !old.Done)))
				TodoCompleted?.Invoke(_uptimeStopwatch.Elapsed.TotalSeconds);
			return current with { Todos = todos };
		});
		InvalidateIsland();
	}

	private void ShowNoteEditor()
	{
		_textEditor.ShowMultilineTextEditor(_settingsStore.Current, () => _settingsStore.Current.NoteText, noteText =>
		{
			_settingsStore.QueueEdit(current => current with { NoteText = noteText });
			InvalidateWidgetTileCache(WidgetTiles.Note);
			InvalidateIsland();
		});
	}

	private void ShowCalculatorEditor()
	{
		_calculator.Show(_settingsStore.Current, _settingsStore.Current.CalcLine,
			(from, to) => _currencyRateService.Snapshot.GetExchangeRate(from, to), SaveCalculation);
	}

	private void SaveCalculation(string expression, string result)
	{
		_settingsStore.QueueEdit(current => current with { CalcLine = expression, CalcAnswer = result });
		InvalidateWidgetTileCache(WidgetTiles.Calculator);
		InvalidateIsland();
	}

	private void OpenSiteStatus(int index)
	{
		var sites = _websiteWidgetService.GetSiteStatuses();
		if (index < 0 || index >= sites.Count) return;
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(sites[index].Site.ToString())
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Website widget: open: " + exception.Message);
		}
	}

	private void OpenPhotoFolder()
	{
		string? photoPath = _photoFolderLoader?.CurrentPhotoPath;
		if (photoPath == null)
		{
      _settingsCoordinator.OpenSettingsSection("Widgets", "Widgets");
			return;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(photoPath)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Photos: open: " + exception.Message);
		}
	}

	internal void InvalidateWidgetTileCache(WidgetTiles tile)
	{
		// Service callbacks can run on worker threads. Only the render loop mutates its cache.
		QueueWidgetRefresh(_settingsStore.Current.DesktopWidgets, tile, _desktopWidgetInvalidationQueue);
	}

	internal void QueueTileInvalidation(WidgetTiles tile) =>
		QueueWidgetRefresh(_settingsStore.Current.DesktopWidgets, tile, _desktopWidgetInvalidationQueue);

	internal void InvalidateWidgetName(string widgetName) => _desktopWidgetInvalidationQueue.Enqueue(widgetName);

	internal void DrainInvalidations(Action<string> onInvalidated)
	{
		while (_desktopWidgetInvalidationQueue.TryDequeue(out var name))
			onInvalidated(name);
	}

	internal static void QueueWidgetRefresh(IReadOnlyList<DesktopWidget> widgets, WidgetTiles tile,
		ConcurrentQueue<string> invalidations)
	{
		string name = tile.ToString();
		foreach (var widget in widgets)
			if (NameTagStripper.StripTag(widget.Tile) == name) invalidations.Enqueue(widget.Tile);
	}

	private void InvalidateIsland() => _display.InvalidateIsland();

	public void Dispose()
	{
		_photoFolderLoader?.Dispose();
		_photoFolderLoader = null;
	}

	private struct WidgetSelectionCache
	{
		private string[]? _names;
		private (IReadOnlyList<WidgetTiles> Tiles, WidgetTiles Flags) _selection;

		internal (IReadOnlyList<WidgetTiles> Tiles, WidgetTiles Flags) Resolve(AppSettings settings)
		{
			var names = settings.ChosenWidgets;
			if (_selection.Tiles != null && (names == null ? _names == null : Matches(names)))
				return _selection;

			var tiles = settings.GetSelectedWidgets();
			var flags = WidgetTiles.None;
			for (int i = 0; i < tiles.Count; ++i) flags |= tiles[i];
			_names = names == null ? null : [.. names];
			return _selection = (tiles, flags);
		}

		private readonly bool Matches(IReadOnlyList<string> names)
		{
			if (_names == null || names.Count != _names.Length) return false;
			for (int i = 0; i < _names.Length; ++i)
				if (names[i] != _names[i]) return false;
			return true;
		}
	}

	private sealed class WidgetCityCache
	{
		private (string First, string Second, string Third, TimeSpan Offset) _key;
		private (ClockCity City, IReadOnlyList<ClockCity> Cities) _selection;

		internal (ClockCity City, IReadOnlyList<ClockCity> Cities) Resolve(string first, string second, string third, TimeSpan offset)
		{
			var key = (first, second, third, offset);
			if (_selection.Cities == null || key != _key)
			{
				var primary = TimeZoneCatalog.FindCity(first?.Trim(), offset);
				_selection = (primary, TextLinkParser.ResolveCities([primary.City, second, third], offset));
				_key = key;
			}
			return _selection;
		}
	}
}
