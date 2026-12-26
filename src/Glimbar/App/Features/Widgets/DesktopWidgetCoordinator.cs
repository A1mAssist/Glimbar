using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Settings;
using Glimbar.App.Runtime;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Widgets;

internal sealed class DesktopWidgetCoordinator : IDisposable
{
	private static readonly float WidgetBaseScale = ((float.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_DESKTOP_ZOOM"), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && result > 0.5f && result < 4f) ? result : 1.25f);

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Action<Action> _postToMainThread;
	private readonly Action _invalidateIsland;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly WidgetCoordinator _widgetCoordinator;
	private readonly MediaCoordinator _media;
	private readonly FocusTimerCoordinator _focusCoordinator;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly WeatherService _weatherService;
	private readonly WidgetWindowManager _widgets;
	private readonly bool _traceRenderLoop;
	private readonly DesktopWidgetPlacementCoordinator _placement;
	private readonly DesktopWidgetBackdropCache _backdrops;
	private ProxyCoordinator _proxy = null!;
	// Built later in composition; widgets only render and take input after startup.
	private DisplayCoordinator _display = null!;
	private PanelClickRouter _panelClicks = null!;
	private PanelSnapshotCoordinator _panelSnapshot = null!;
	private CardRecorderCoordinator _cardRecorder = null!;

	private readonly WidgetWakeSchedule _widgetWake = new WidgetWakeSchedule();
	private readonly Dictionary<string, float> _widgetRenderScaleByWidget = new Dictionary<string, float>(StringComparer.Ordinal);
	private readonly Dictionary<string, double> _widgetLastRenderedAt = new Dictionary<string, double>(StringComparer.Ordinal);
	private readonly Dictionary<string, (double At, bool Seen)> _desktopWidgetVisibilityCache = new Dictionary<string, (double, bool)>(StringComparer.Ordinal);
	private readonly HashSet<string> _hiddenDesktopWidgets = new HashSet<string>(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _desktopWidgetRowCounts = new Dictionary<string, int>(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _desktopWidgetContentSignatures = new Dictionary<string, string>(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _desktopWidgetRenderSignatures = new Dictionary<string, string>(StringComparer.Ordinal);

	private DesktopWidgetLayout _desktopLayout;
	private double _nextWidgetVisibilityCheckAt;
	private int _widgetVisibilityChanged;
	private WidgetClockCache _widgetClock;
	private bool _widgetMediaPlaying;
	private Timer? _widgetRefreshTimer;
	private WidgetMusicState _widgetMusic;
	private DesktopSchedule _desktopSchedule;
	private int _widgetTimerWakes, _widgetDraws, _widgetSubmissions;
	private double _nextWidgetReportAt;

	internal DesktopWidgetCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> postToMainThread,
		Action invalidateIsland,
		SettingsCoordinator settingsCoordinator,
		WidgetCoordinator widgetCoordinator,
		MediaCoordinator media,
		FocusTimerCoordinator focus,
		Stopwatch uptimeStopwatch,
		WeatherService weatherService,
		WidgetWindowManager widgets,
		bool traceRenderLoop)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
		_invalidateIsland = invalidateIsland;
		_settingsCoordinator = settingsCoordinator;
		_widgetCoordinator = widgetCoordinator;
		_media = media;
		_focusCoordinator = focus;
		_uptimeStopwatch = uptimeStopwatch;
		_weatherService = weatherService;
		_widgets = widgets;
		_traceRenderLoop = traceRenderLoop;
		_placement = new DesktopWidgetPlacementCoordinator(
			settingsStore, widgets, widgetCoordinator, invalidateIsland, WidgetBaseScale);
		_backdrops = new DesktopWidgetBackdropCache(settingsStore, widgets, WidgetBaseScale);
	}

	internal void AttachCollaborators(
		DisplayCoordinator display,
		PanelClickRouter panelClicks,
		PanelSnapshotCoordinator panelSnapshot,
		CardRecorderCoordinator cardRecorder)
	{
		_display = display;
		_panelClicks = panelClicks;
		_panelSnapshot = panelSnapshot;
		_cardRecorder = cardRecorder;
	}

	internal WidgetTiles ConfiguredTiles => _desktopLayout.Configured;

	internal WidgetTiles VisibleTiles => _desktopLayout.Visible;

	internal bool HasBackdropTiles => _desktopLayout.HasBackdropTiles;

	internal bool IsVisible(WidgetTiles tile) => (_desktopLayout.Visible & tile) != 0;

	internal bool NeedsRender => _desktopLayout.Visible != WidgetTiles.None ||
		!_desktopLayout.Items.IsEmpty || _backdrops.RequestedWallpaper;

	internal void AttachProxy(ProxyCoordinator proxy) => _proxy = proxy;

	internal void RequestWidgetVisibilityCheck()
	{
		// WinEvent and WPF callbacks must not mutate the render loop's dictionaries.
		if (Interlocked.Exchange(ref _widgetVisibilityChanged, 1) == 0) _display.RedrawPrimaryIsland();
	}

	internal void ResetVisibilityCheck() => _nextWidgetVisibilityCheckAt = 0;

	internal bool IsOnScreen(string widgetName) =>
		_desktopWidgetVisibilityCache.TryGetValue(widgetName, out var state) && state.Seen;

	internal void RefreshVisibility(double now)
	{
		var settings = _settingsStore.Current;
		bool requested = Interlocked.Exchange(ref _widgetVisibilityChanged, 0) != 0;
		var previous = _desktopLayout.Items;
		bool changed = _desktopLayout.Update(settings.SceneDesktopWidgets, settings.TextWidgetText, settings.ClockStyle);
		_proxy.RefreshRelevance();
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
			bool visible = _widgets.IsTileVisible(key, fullscreen[..count]);
			_desktopWidgetVisibilityCache[key] = (now, visible);
      if (!DesktopWidgetPolicy.UpdateWidgetDisplay(key, visible ? _widgetCoordinator.GetWidgetPixelScale(key) : null, _hiddenDesktopWidgets, _widgetRenderScaleByWidget))
				continue;
			changed = true;
			_widgetLastRenderedAt.Remove(key);
			_desktopWidgetRenderSignatures.Remove(key);
		}
		if (changed)
		{
			_desktopLayout.UpdateVisibility(_desktopWidgetVisibilityCache);
			_proxy.RefreshRelevance();
			_desktopSchedule = default;
		}
		if (changed || requested) _backdrops.InvalidateRegions();
		if (IsVisible(WidgetTiles.DayClock | WidgetTiles.AnalogClock))
			_widgetClock.Update(DateTime.Now, settings, _desktopLayout.Items, _widgetLastRenderedAt);
	}

	internal void Render(double nowSeconds, PanelFrame panelFrame)
	{
		_widgets.WidgetPositionChanged ??= _placement.TrackDesktopWidgetPosition;
		DrainWidgetInvalidations();
		if (_traceRenderLoop) ReportWidgetActivity(nowSeconds);
		if (_desktopLayout.Visible == WidgetTiles.None || _islandWindows.Count == 0)
		{
			_backdrops.Suspend(_widgetLastRenderedAt);
			_widgetMusic = default;
			_desktopSchedule = default;
			ScheduleWidgetRefresh(double.PositiveInfinity);
			return;
		}

		var window = _islandWindows[0];
		bool useLiveFrames = UpdateWidgetBackdrops(window, nowSeconds);
		bool hasMusic = (_desktopLayout.Visible & (WidgetTiles.MusicCover | WidgetTiles.MusicRecord)) != 0;
    var media = hasMusic ? _media.Session.Snapshot : MediaSnapshot.Empty;
    var musicState = hasMusic ? WidgetMusicState.From(media, _media.Artwork) : default;
		var musicChanged = hasMusic ? musicState.ChangesSince(_widgetMusic) : WidgetTiles.None;
    bool timerRunning = IsVisible(WidgetTiles.Timer) && _focusCoordinator.Timer.IsRunning();
		if (musicChanged == WidgetTiles.None && (!useLiveFrames || !_backdrops.HasFreshFrames) &&
			_desktopSchedule.CanWait(nowSeconds, _widgetLastRenderedAt.Count, timerRunning, _display.ChromaOnDesktopWidgets))
		{
			// A one-shot that fired early still needs to be re-armed.
			ScheduleWidgetRefresh(_desktopSchedule.NextAt);
			return;
		}
		_widgetMediaPlaying = media.IsPlaying;
		double nextAt = double.PositiveInfinity;

		foreach (ref readonly var widget in _desktopLayout.Items)
		{
			string key = widget.Key;
			var tile = widget.Tile;
			if (tile == WidgetTiles.None || !IsOnScreen(key)) continue;
			bool music = tile is WidgetTiles.MusicCover or WidgetTiles.MusicRecord;
			var backdrop = useLiveFrames ? _backdrops.GetFrame(key) : null;
			bool newFrame = backdrop != null && _backdrops.ConsumeFresh(key);
			bool invalidated = newFrame || (musicChanged & tile) != 0;
			double? last = !invalidated && _widgetLastRenderedAt.TryGetValue(key, out double at) ? at : null;
			bool onChange = DesktopWidgetPolicy.RefreshOnChange(tile, _widgetMediaPlaying, _display.ChromaOnDesktopWidgets);
			if (onChange && last.HasValue) continue;
			var plan = DesktopWidgetPolicy.PlanWidgetRefresh(tile, true, timerRunning, _widgetMediaPlaying, _display.ChromaOnDesktopWidgets,
				nowSeconds, last);
			if (plan.Draw)
			{
				float scale = _widgetRenderScaleByWidget[key];
        if (music) window.Renderer.SetMediaSnapshot(media, _media.Artwork);
				bool drawn = WidgetTypeRules.IsStandalone(tile)
					? RenderDesktopWidgetText(window, widget, scale)
					: DrawDesktopTile(window, widget, scale, backdrop, panelFrame.ForDesktop(tile));
				if (onChange && !drawn) _widgetLastRenderedAt.Remove(key);
				else _widgetLastRenderedAt[key] = nowSeconds;
				if (onChange && drawn) continue;
				if (drawn && tile == WidgetTiles.Proxy && window.Renderer.ProxyModeAnimating)
				{
					// Keep drawing the proxy widget every frame until the mode pill settles.
					_widgetLastRenderedAt.Remove(key);
					nextAt = Math.Min(nextAt, nowSeconds + _display.GetScrollAwareFrameIntervalSeconds());
					continue;
				}
			}
			nextAt = Math.Min(nextAt, plan.NextAt);
		}
		_widgetMusic = musicState;
		_desktopSchedule = new DesktopSchedule(nextAt, _widgetLastRenderedAt.Count, timerRunning, _display.ChromaOnDesktopWidgets);
		ScheduleWidgetRefresh(nextAt);
	}

	internal void Restore()
	{
		RestoreDesktopWidgets();
	}

	internal void ClearDesktopWidgets()
	{
		_settingsStore.QueueEdit(settings => settings with { DesktopWidgets = [] });
		_invalidateIsland();
	}

	internal void InvalidateRenderCache()
	{
		InvalidateDesktopWidgetRenderCache();
	}

	internal void InvalidateWidget(string widgetName)
	{
		_desktopSchedule = default;
    _widgetCoordinator.InvalidateWidgetName(widgetName);
		_invalidateIsland();
	}

	internal void QueueTileRefresh(WidgetTiles tile)
	{
    _widgetCoordinator.QueueTileInvalidation(tile);
		_desktopSchedule = default;
	}

	internal void Arrange(string? anchorTile = null)
	{
		_placement.ArrangeDesktopWidgets(anchorTile);
	}

	internal void PlaceDesktopWidget(IslandWindow window, WidgetTiles tile) =>
		_placement.PlaceDesktopWidget(window, tile, placementTile => RenderDesktopWidgetForPlacement(window, placementTile));

	private TilePicture? RenderDesktopWidgetForPlacement(IslandWindow window, WidgetTiles tile)
	{
		var display = WidgetTypeRules.ForDisplay(tile, _settingsStore.Current.ClockStyle);
		return WidgetTypeRules.IsStandalone(display)
			? RenderDesktopWidgetTile(window, display)
			: window.Renderer.RenderWidgetPicture(tile, _panelSnapshot.Build(_uptimeStopwatch.Elapsed.TotalSeconds),
				DateTimeOffset.Now, _widgetCoordinator.GetWidgetTileScale(window), WidgetBaseScale, default);
	}

	internal AppSettings PlaceWidgetOnMonitor(AppSettings settings, string name, double x, double y) =>
		_placement.PlaceWidgetOnMonitor(settings, name, x, y);

	private void RestoreDesktopWidgets()
	{
		_widgets.WidgetVisibilityChanged = RequestWidgetVisibilityCheck;
		var current = _settingsStore.Current;
		_widgets.SyncDesktopWidgets(current.SceneDesktopWidgets,
			widget =>
			{
				_placement.CommitPosition(widget);
				RequestWidgetVisibilityCheck();
			},
			name =>
			{
				AppLogger.Log($"Widgets: {name} taken off the desktop");
				_settingsStore.QueueEdit(settings => settings with
				{
					DesktopWidgets = settings.DesktopWidgets.Where(widget => widget.Tile != name).ToList().AsReadOnly()
				});
				_invalidateIsland();
			},
			(name, hit) => _postToMainThread(() => HandleDesktopWidgetHit(name, hit)),
			(name, delta) => _postToMainThread(() => ResizeWidgetByDelta(name, delta)),
			(name, amount) => _postToMainThread(() => _placement.ResizeDesktopWidget(name, amount)),
			(name, drag) => _postToMainThread(() => _placement.HandleDesktopWidgetResize(name, drag)),
			color => _postToMainThread(() =>
			{
				_settingsStore.QueueEdit(settings => settings with { DayClockColor = DatePartFormatter.NormalizeColor(color) });
				_invalidateIsland();
			}),
			style => _postToMainThread(() =>
			{
				_settingsStore.QueueEdit(settings => settings with { DayClockStyle = DatePartFormatter.NormalizeStyle(style) });
				_invalidateIsland();
			}),
			locked =>
			{
				_settingsStore.QueueEdit(settings => settings with { LockDesktopWidgets = locked });
				_invalidateIsland();
			},
			name => _postToMainThread(() => _placement.ResetDesktopWidgetSize(name)),
			name => _postToMainThread(() => _placement.ArrangeDesktopWidgets(name)));
		InvalidateDesktopWidgetRenderCache();
		_desktopWidgetContentSignatures.Clear();
		_desktopWidgetVisibilityCache.Clear();
		_widgetRenderScaleByWidget.Clear();
		_hiddenDesktopWidgets.Clear();
		_nextWidgetVisibilityCheckAt = 0;
		ScheduleWidgetRefresh(double.PositiveInfinity);
		_backdrops.Subscribe(_display.RedrawPrimaryIsland);
		_invalidateIsland();
	}

	private void HandleDesktopWidgetHit(string widgetName, Hit hit)
	{
		if (_proxy.HandleDesktopHit(widgetName, hit))
			return;
		if (_islandWindows.Count == 0)
		{
			return;
		}
		switch (hit.Kind)
		{
			case IslandHit.WidgetSettings:
      _settingsCoordinator.OpenSettingsSection("Widgets", NameTagStripper.StripTag(widgetName) == nameof(WidgetTiles.Clock) ? "Clock" : "Widgets");
				return;
			case IslandHit.TextWidgetEdit:
      _widgetCoordinator.ShowDesktopWidgetLabelEditor(widgetName);
				return;
			case IslandHit.TodoScroll:
				AdjustWidgetRowCount(widgetName, (int _, int itemCount, int visibleRows) => WidgetRowMetrics.OffsetForProgress((double)hit.Index / 1000.0, itemCount, visibleRows));
				return;
			case IslandHit.PlayPause:
			case IslandHit.Next:
			case IslandHit.Previous:
			case IslandHit.TimerToggle:
			case IslandHit.TimerReset:
			case IslandHit.TimerShorter:
			case IslandHit.TimerLonger:
			case IslandHit.TodoToggle:
			case IslandHit.TodoAdd:
			case IslandHit.PhotoOpen:
			case IslandHit.NoteOpen:
			case IslandHit.CalcOpen:
			case IslandHit.SiteOpen:
				_panelClicks.HandleIslandClick(_islandWindows[0], hit, 0f, 0f);
				_widgetLastRenderedAt.Remove(widgetName);
				_invalidateIsland();
				return;
		}
		AppLogger.Log($"Desktop widget {widgetName}: {hit.Kind} is not a widget's button");
	}

	private int GetTodoItemCount() => _settingsStore.Current.Todos.Count;

	private SKSize MeasureWidgetTile(IslandWindow window, WidgetTiles tile)
	{
		return window.Renderer.GetWidgetSize(tile, GetTodoItemCount());
	}

	private void AdjustWidgetRowCount(string widgetName, Func<int, int, int, int> adjust)
	{
		int itemCount = GetTodoItemCount();
		int visibleRows = WidgetRowMetrics.ClampRowCount(itemCount);
		int currentOffset = WidgetRowMetrics.ClampOffset(_desktopWidgetRowCounts.GetValueOrDefault(widgetName), itemCount, visibleRows);
		int nextOffset = adjust(currentOffset, itemCount, visibleRows);
		if (nextOffset != currentOffset)
		{
			_desktopWidgetRowCounts[widgetName] = nextOffset;
			_widgetLastRenderedAt.Remove(widgetName);
			_display.RedrawPrimaryIsland();
		}
	}

	private void ResizeWidgetByDelta(string widgetName, int delta)
	{
		if (delta == 0)
		{
			return;
		}
		if (NameTagStripper.StripTag(widgetName) == "Todo")
		{
			AdjustWidgetRowCount(widgetName, (int currentOffset, int itemCount, int visibleRows) => WidgetRowMetrics.ScrollIntoView(currentOffset, delta, itemCount, visibleRows));
		}
		else if (NameTagStripper.StripTag(widgetName) == nameof(WidgetTiles.Proxy))
		{
			if (!_proxy.HandleDesktopWheel(widgetName, delta))
				_placement.ResizeDesktopWidget(widgetName, delta);
		}
		else
		{
			_placement.ResizeDesktopWidget(widgetName, delta);
		}
	}

	private void ScheduleWidgetRefresh(double nextAt)
	{
		if (_widgetWake.ChangeDelay(nextAt, _uptimeStopwatch.Elapsed.TotalSeconds) is not int delayMs) return;
		_widgetRefreshTimer ??= new Timer(_ =>
		{
			_widgetWake.Fired();
			if (_traceRenderLoop) Interlocked.Increment(ref _widgetTimerWakes);
			_display.RedrawPrimaryIsland();
		}, null, Timeout.Infinite, Timeout.Infinite);
		_widgetRefreshTimer.Change(delayMs, Timeout.Infinite);
	}

	internal float GetDesktopWidgetSizeScale(string widgetName) =>
		_placement.GetDesktopWidgetSizeScale(widgetName);

	private TilePicture? RenderDesktopWidgetTile(IslandWindow host, WidgetTiles tile, float? pixelScale = null,
		int? sizePercent = null, string? text = null, DateTimeOffset? timestamp = null)
	{
		var settings = _settingsStore.Current;
		var now = timestamp ?? DateTimeOffset.Now;
    float scale = pixelScale ?? _widgetCoordinator.GetWidgetTileScale(host);
		int size = sizePercent ?? WidgetTypeRules.DefaultSize(tile, settings.DayClockSize);
		return tile switch
		{
			WidgetTiles.AnalogClock => host.Renderer.RenderAnalogClockPicture(now, scale, size, settings.DayClockColor),
			WidgetTiles.PlainWeather => host.Renderer.RenderWeatherPicture(_weatherService.WeatherSnapshot, scale, size, settings.DayClockColor),
			WidgetTiles.Text => host.Renderer.RenderTextPicture(text ?? GetDesktopWidgetLabel(null), scale, size),
			_ => host.Renderer.RenderDayClockPicture(now, scale, size, settings.DayClockColor, settings.DayClockStyle),
		};
	}

	private string GetDesktopWidgetLabel(string? widgetName)
	{
		var settings = _settingsStore.Current;
		var widget = widgetName is null ? null : settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		return LabelTextNormalizer.NormalizeOrFallback(widget?.Text, settings.TextWidgetText);
	}

	private void ReportWidgetActivity(double now)
	{
		if (now < _nextWidgetReportAt) return;
		int wakes = Interlocked.Exchange(ref _widgetTimerWakes, 0);
		if (_settingsStore.Current.DesktopWidgets.Count > 0 || wakes > 0 || _widgetDraws > 0)
			AppLogger.Log($"widgets: {wakes} timer wakes, {_widgetDraws} draws, {_widgetSubmissions} pictures submitted");
		_widgetDraws = _widgetSubmissions = 0;
		_nextWidgetReportAt = now + 10;
	}

	private bool UpdateWidgetBackdrops(IslandWindow window, double nowSeconds) =>
		_backdrops.Update(window, nowSeconds, _cardRecorder, in _desktopLayout, _desktopWidgetVisibilityCache,
			_widgetRenderScaleByWidget, _widgetLastRenderedAt);

	internal static void InvalidateMovedBackdrops(Dictionary<string, NativeRect>? previous,
		Dictionary<string, NativeRect> current, Dictionary<string, GlassBackdrop> frames,
		HashSet<string> fresh, Dictionary<string, double> rendered) =>
		DesktopWidgetBackdropCache.InvalidateMovedBackdrops(previous, current, frames, fresh, rendered);

	private bool DrawDesktopTile(IslandWindow window, in DesktopTile widget, float scale,
		GlassBackdrop? frame, PanelContent content)
	{
		string key = widget.Key;
		var tile = widget.Tile;
		try
		{
			if (tile == WidgetTiles.Proxy)
			{
				ProxyDesktopViewState proxy = _proxy.GetDesktopState(key);
				content = content with { ProxyListOpen = proxy.ListOpen, ProxyScroll = proxy.Scroll };
			}
			float widgetScale = WidgetSizeRules.ScaleForPercent(tile, WidgetBaseScale,
				widget.Size ?? WidgetSizeRules.DefaultTileSize);
			if (_backdrops.WallpaperBackdrop is { } wallpaper && _widgets.TryGetTileOrigin(key, out var origin))
			{
				var size = MeasureWidgetTile(window, tile);
				float pixels = scale * widgetScale;
				window.Renderer.WidgetOrigin = new SKPointI(origin.Item1, origin.Item2);
				window.Renderer.WidgetBackdrop = frame ?? WallpaperGlassService.WithRegionLuminance(wallpaper,
					SKRectI.Create(origin.Item1, origin.Item2, (int)(size.Width * pixels), (int)(size.Height * pixels)));
			}
			SKPoint? press = _placement.GetPressPosition(key);
			var view = new DesktopView(press, _desktopWidgetRowCounts.GetValueOrDefault(key));
			if (_traceRenderLoop) _widgetDraws++;
			var picture = window.Renderer.RenderWidgetPicture(tile, content, DateTimeOffset.Now, scale, widgetScale, view);
			if (picture == null) return false;
			SubmitWidgetPicture(key, picture);
			return true;
		}
		catch (Exception ex)
		{
			AppLogger.Log($"Desktop widget {key}: {ex.Message}");
			return false;
		}
		finally
		{
			window.Renderer.WidgetBackdrop = null;
		}
	}

	private bool RenderDesktopWidgetText(IslandWindow host, in DesktopTile widget, float scale)
	{
		var settings = _settingsStore.Current;
		string key = widget.Key;
		var tile = widget.Tile;
		DateTimeOffset now = DateTimeOffset.Now;
		string? value = tile switch
		{
			WidgetTiles.AnalogClock => ClockDigits.GetMinuteKey(now),
			WidgetTiles.PlainWeather => IslandRenderer.GetWeatherPictureKey(_weatherService.WeatherSnapshot),
			WidgetTiles.Text => LabelTextNormalizer.Normalize(widget.Text),
			_ => DatePartFormatter.FormatDayClock(now, TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture).ToString(),
		};
		int size = widget.Size ?? WidgetTypeRules.DefaultSize(tile, settings.DayClockSize);
		string signature = $"{value}|{size}|{settings.DayClockColor}|{settings.DayClockStyle}|{scale}";
		if (_desktopWidgetRenderSignatures.GetValueOrDefault(key) == signature) return true;
		try
		{
			if (_traceRenderLoop) _widgetDraws++;
			var picture = RenderDesktopWidgetTile(host, tile, scale, size, value, now);
			if (picture == null) return false;
			SubmitWidgetPicture(key, picture);
			_desktopWidgetRenderSignatures[key] = signature;
			return true;
		}
		catch (Exception ex)
		{
			AppLogger.Log($"Desktop widget {key}: {ex.Message}");
			return false;
		}
	}

	private void SubmitWidgetPicture(string key, TilePicture picture)
	{
		_widgets.PublishTilePicture(key, picture);
		if (_traceRenderLoop) _widgetSubmissions++;
	}

	private void InvalidateDesktopWidgetRenderCache()
	{
		_desktopSchedule = default;
		_backdrops.InvalidateRegions();
		_widgetLastRenderedAt.Clear();
		_desktopWidgetRenderSignatures.Clear();
	}

	private void DrainWidgetInvalidations() =>
    _widgetCoordinator.DrainInvalidations(name => _widgetLastRenderedAt.Remove(name));

	public void Dispose()
	{
		_widgets.WidgetVisibilityChanged -= RequestWidgetVisibilityCheck;
		_widgets.WidgetPositionChanged -= _placement.TrackDesktopWidgetPosition;
		_backdrops.Unsubscribe();
		_widgetRefreshTimer?.Dispose();
		_widgetRefreshTimer = null;
		_backdrops.Suspend(_widgetLastRenderedAt);
	}

}
