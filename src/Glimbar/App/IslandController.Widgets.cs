using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Core.Common;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private float GetWidgetTileScale(IslandWindow window)
	{
		return global::Glimbar.Core.Widgets.Data.VolumeScale.ToPercent(window.Scale, Math.Clamp(_settings.Size, 70, 150));
	}

	private float GetWidgetPixelScale(string widgetName)
	{
		if (!IslandWindowHost.TryGetTileOrigin(widgetName, out (int, int) origin))
		{
			return GetWidgetTileScale(IslandWindow);
		}
		nint monitorHandle = Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = origin.Item1 + 1,
			Y = origin.Item2 + 1
		}, 2u);
		return global::Glimbar.Core.Widgets.Data.VolumeScale.NormalizeVolume((monitorHandle != 0 && Win32NativeApi.GetDpiForMonitor(monitorHandle, 0, out uint dpiX, out _) == 0) ? dpiX : 0u);
	}

	private PhotoFolderLoader PhotoFolderLoader => _photoFolderLoader ?? (_photoFolderLoader = new PhotoFolderLoader((Action callback) =>
		{
			PostToMainThread(() =>
			{
				callback();
				_redraw.Request();
				InvalidateWidgetTileCache(WidgetTiles.Photos);
			});
		}));

	private WidgetSelectionCache _widgetSelection;
	private DesktopWidgetLayout _desktopLayout;

	private IReadOnlyList<WidgetTiles> GetEnabledWidgetTiles(AppSettings settings) => _widgetSelection.Resolve(settings).Tiles;

	private bool IsWidgetEnabled(AppSettings settings, WidgetTiles tile)
	{
		if ((_widgetSelection.Resolve(settings).Flags & tile) != 0) return true;
		foreach (var widget in settings.DesktopWidgets)
		{
			string name = NameTagStripper.StripTag(widget.Tile);
			if (Enum.TryParse(name, out WidgetTiles parsed) && (parsed & tile) != 0 && Enum.GetName(parsed) == name) return true;
		}
		return false;
	}

	private bool HasWeatherOrIdleFace(AppSettings settings) =>
		IsWidgetEnabled(settings, WidgetTiles.Weather | WidgetTiles.PlainWeather | WidgetTiles.Air | WidgetTiles.Sun) ||
		IdleFaceCatalog.IsWeatherFace(IdleFaceCatalog.ParseFaceKind(settings.IdleShows));

	private bool IsWidgetPanelVisible()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded
				&& window.PanelController.CurrentPanel == CardPanel.Widgets)
				return true;
		}
		return false;
	}

	private bool IsDesktopWidgetVisible(WidgetTiles tile) => (_desktopLayout.Visible & tile) != 0;

	private double _nextWidgetVisibilityCheckAt;
	private int _widgetVisibilityChanged;
	private WidgetClockCache _widgetClock;

	private void RequestWidgetVisibilityCheck()
	{
		// WinEvent and WPF callbacks must not mutate the render loop's dictionaries.
		if (Interlocked.Exchange(ref _widgetVisibilityChanged, 1) == 0) RedrawPrimaryIsland();
	}

	private void RefreshDesktopWidgetVisibility(double now)
	{
		bool requested = Interlocked.Exchange(ref _widgetVisibilityChanged, 0) != 0;
		var previous = _desktopLayout.Items;
		bool changed = _desktopLayout.Update(_settings.DesktopWidgets, _settings.TextWidgetText, _settings.ClockStyle);
		_proxySurfaceRelevant = IsProxySurfaceRelevant();
		// RestoreDesktopWidgets resets the probe time when a replacement list already synced.
		if (changed && _nextWidgetVisibilityCheckAt != 0 && _desktopLayout.InvalidateEdits(previous, _widgetLastRenderedAt))
			RestoreDesktopWidgets();
		if (_desktopLayout.Items.IsEmpty)
		{
			_nextWidgetVisibilityCheckAt = double.PositiveInfinity;
			return;
		}
		if (!changed && !requested && now < _nextWidgetVisibilityCheckAt) return;
		// The normal idle loop also catches windows that moved without a foreground change.
		_nextWidgetVisibilityCheckAt = now + 0.5;
		Span<NativeRect> fullscreen = stackalloc NativeRect[_islandWindows.Count];
		int count = 0;
		foreach (var window in _islandWindows)
			if (window.CurrentOcclusion == Occlusion.Fullscreen) fullscreen[count++] = window.Monitor.Bounds;
		foreach (ref readonly var item in _desktopLayout.Items)
		{
			string key = item.Key;
			bool visible = IslandWindowHost.IsTileVisible(key, fullscreen[..count]);
			_desktopWidgetVisibilityCache[key] = (now, visible);
			if (!UpdateWidgetDisplay(key, visible ? GetWidgetPixelScale(key) : null, _hiddenDesktopWidgets, _widgetRenderScaleByWidget))
				continue;
			changed = true;
			_widgetLastRenderedAt.Remove(key);
			_desktopWidgetRenderSignatures.Remove(key);
		}
		if (changed)
		{
			_desktopLayout.UpdateVisibility(_desktopWidgetVisibilityCache);
			_proxySurfaceRelevant = IsProxySurfaceRelevant();
			_desktopSchedule = default;
		}
		if (changed || requested) InvalidateWidgetRegions();
		if (IsDesktopWidgetVisible(WidgetTiles.DayClock | WidgetTiles.AnalogClock))
			_widgetClock.Update(DateTime.Now, _settings, _desktopLayout.Items, _widgetLastRenderedAt);
	}

	internal static bool UpdateWidgetDisplay(string key, float? scale, HashSet<string> hidden, Dictionary<string, float> scales)
	{
		if (!scale.HasValue) return hidden.Add(key);
		if (!hidden.Remove(key) && scales.TryGetValue(key, out float old) && old == scale.Value) return false;
		scales[key] = scale.Value;
		return true;
	}

	private bool IsDesktopWidgetOnScreen(string widgetName) =>
		_desktopWidgetVisibilityCache.TryGetValue(widgetName, out var state) && state.Seen;

	private WidgetTiles? _activeWidgetServices;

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
			_screenTimeTracker.SampleForegroundApp(foregroundWatcher.ForegroundProcessName, foregroundWatcher.ForegroundPid, gameActive, _mediaSession.Snapshot.IsPlaying);
		}
		else
		{
			_screenTimeTracker.ResetSampleTime();
		}
	}

	private bool HasLiveWidgetPanel() => IsWidgetPanelVisible() &&
		(_widgetSelection.Resolve(_settings).Flags & (WidgetTiles.Website | WidgetTiles.Ping |
			WidgetTiles.PlayTime | WidgetTiles.ScreenTime | WidgetTiles.Progress)) != 0;

	private readonly BatteryDeviceList _batteryDevices = new();

	private IReadOnlyList<BluetoothDeviceInfo> CollectBluetoothDevices() => _batteryDevices.Resolve(
		_bluetoothDeviceService.GetConnectedDevices(), _controllerBatteryService.GetDevices());

	private readonly WidgetCityCache _widgetCities = new();

	internal sealed class WidgetCityCache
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

	private WidgetExtras BuildWidgetExtras(DateTimeOffset now)
	{
		AppSettings settings = _settings;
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

	private void RefreshWidgetPanel()
	{
		bool widgetPanelVisible = IsWidgetPanelVisible();
		_priceTicker?.SetWidgetPanelVisible(widgetPanelVisible);
		var selected = _widgetSelection.Resolve(_settings).Flags;
		var services = WidgetServices(selected, widgetPanelVisible, _desktopLayout.Configured,
			_desktopLayout.Visible, IslandWindowHost.IsCalculatorOpen);
		RefreshWidgetServiceStates(services);
		if ((services & WidgetTiles.Photos) != 0)
		{
			PhotoFolderLoader.LoadNextPhotoIfDue(true, _settings.PhotosFolder);
		}
	}

	internal static WidgetTiles WidgetServices(WidgetTiles selected, bool panelVisible, WidgetTiles desktop,
		WidgetTiles visibleDesktop, bool calculatorOpen)
	{
		var visible = visibleDesktop | (panelVisible ? selected : WidgetTiles.None);
		return ((selected | desktop) & (WidgetTiles.Website | WidgetTiles.Currency | WidgetTiles.ScreenTime | WidgetTiles.PlayTime)) |
			(visible & (WidgetTiles.Ping | WidgetTiles.Photos)) | (calculatorOpen ? WidgetTiles.Currency : WidgetTiles.None);
	}
}
