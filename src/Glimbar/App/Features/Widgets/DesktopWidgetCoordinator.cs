using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Panel;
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
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly Action<Action> _postToMainThread;
	private readonly Action _invalidateIsland;
	private readonly Action _redrawPrimaryIsland;
	private readonly Action<string, string> _openSettings;
	private readonly Action<Hit> _handlePrimaryIslandClick;
	private readonly Action<string?> _showDesktopWidgetLabelEditor;
	private readonly Func<IslandWindow, float> _getWidgetTileScale;
	private readonly Func<string, float> _getWidgetPixelScale;
	private readonly Action<string> _invalidateWidgetName;
	private readonly Action<WidgetTiles> _queueTileInvalidations;
	private readonly Action<Action<string>> _drainWidgetInvalidations;
	private readonly Func<MediaSnapshot> _mediaSnapshot;
	private readonly Func<SKImage?> _mediaArtwork;
	private readonly FocusTimer _focusTimer;
	private readonly Func<bool> _chromaOnDesktopWidgets;
	private readonly Func<double, PanelContent> _buildPanelContent;
	private readonly Func<double> _uptimeSeconds;
	private readonly Func<double> _scrollAwareFrameIntervalSeconds;
	private readonly Func<AppSettings, string> _resolveEffectiveSurface;
	private readonly WeatherService _weatherService;
	private readonly WidgetWindowManager _widgets;
	private readonly bool _traceRenderLoop;
	private ProxyCoordinator _proxy = null!;

	private readonly WidgetWakeSchedule _widgetWake = new WidgetWakeSchedule();
	private readonly Dictionary<string, float> _widgetRenderScaleByWidget = new Dictionary<string, float>(StringComparer.Ordinal);
	private readonly Dictionary<string, double> _widgetLastRenderedAt = new Dictionary<string, double>(StringComparer.Ordinal);
	private readonly Dictionary<string, GlassBackdrop> _desktopWidgetBackdrops = new Dictionary<string, GlassBackdrop>(StringComparer.Ordinal);
	private readonly HashSet<string> _freshDesktopWidgetBackdrops = new HashSet<string>(StringComparer.Ordinal);
	private readonly Dictionary<string, (double At, bool Seen)> _desktopWidgetVisibilityCache = new Dictionary<string, (double, bool)>(StringComparer.Ordinal);
	private readonly HashSet<string> _hiddenDesktopWidgets = new HashSet<string>(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _desktopWidgetRowCounts = new Dictionary<string, int>(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _desktopWidgetResizeSizes = new Dictionary<string, int>(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _desktopWidgetContentSignatures = new Dictionary<string, string>(StringComparer.Ordinal);
	private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKPoint> _desktopWidgetPressPositions = new System.Collections.Concurrent.ConcurrentDictionary<string, SKPoint>();
	private readonly Dictionary<string, string> _desktopWidgetRenderSignatures = new Dictionary<string, string>(StringComparer.Ordinal);

	private DesktopWidgetLayout _desktopLayout;
	private double _nextWidgetVisibilityCheckAt;
	private int _widgetVisibilityChanged;
	private WidgetClockCache _widgetClock;
	private GlassBackdrop? _desktopWidgetGlassBackdrop;
	private bool _widgetMediaPlaying;
	private Timer? _widgetRefreshTimer;
	private bool _requestedWidgetWallpaper, _followingWidgetWallpaper;
	private Dictionary<string, NativeRect>? _widgetBackdropRegions;
	private Dictionary<string, NativeRect>? _previousWidgetRegions;
	private WidgetMusicState _widgetMusic;
	private DesktopSchedule _desktopSchedule;
	private int _widgetTimerWakes, _widgetDraws, _widgetSubmissions;
	private double _nextWidgetReportAt;

	internal DesktopWidgetCoordinator(
		RuntimeSettingsStore settingsStore,
		Func<IReadOnlyList<IslandWindow>> islandWindows,
		Action<Action> postToMainThread,
		Action invalidateIsland,
		Action redrawPrimaryIsland,
		Action<string, string> openSettings,
		Action<Hit> handlePrimaryIslandClick,
		Action<string?> showDesktopWidgetLabelEditor,
		Func<IslandWindow, float> getWidgetTileScale,
		Func<string, float> getWidgetPixelScale,
		Action<string> invalidateWidgetName,
		Action<WidgetTiles> queueTileInvalidations,
		Action<Action<string>> drainWidgetInvalidations,
		Func<MediaSnapshot> mediaSnapshot,
		Func<SKImage?> mediaArtwork,
		FocusTimer focusTimer,
		Func<bool> chromaOnDesktopWidgets,
		Func<double, PanelContent> buildPanelContent,
		Func<double> uptimeSeconds,
		Func<double> scrollAwareFrameIntervalSeconds,
		Func<AppSettings, string> resolveEffectiveSurface,
		WeatherService weatherService,
		WidgetWindowManager widgets,
		bool traceRenderLoop)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
		_invalidateIsland = invalidateIsland;
		_redrawPrimaryIsland = redrawPrimaryIsland;
		_openSettings = openSettings;
		_handlePrimaryIslandClick = handlePrimaryIslandClick;
		_showDesktopWidgetLabelEditor = showDesktopWidgetLabelEditor;
		_getWidgetTileScale = getWidgetTileScale;
		_getWidgetPixelScale = getWidgetPixelScale;
		_invalidateWidgetName = invalidateWidgetName;
		_queueTileInvalidations = queueTileInvalidations;
		_drainWidgetInvalidations = drainWidgetInvalidations;
		_mediaSnapshot = mediaSnapshot;
		_mediaArtwork = mediaArtwork;
		_focusTimer = focusTimer;
		_chromaOnDesktopWidgets = chromaOnDesktopWidgets;
		_buildPanelContent = buildPanelContent;
		_uptimeSeconds = uptimeSeconds;
		_scrollAwareFrameIntervalSeconds = scrollAwareFrameIntervalSeconds;
		_resolveEffectiveSurface = resolveEffectiveSurface;
		_weatherService = weatherService;
		_widgets = widgets;
		_traceRenderLoop = traceRenderLoop;
	}

	internal WidgetTiles ConfiguredTiles => _desktopLayout.Configured;

	internal WidgetTiles VisibleTiles => _desktopLayout.Visible;

	internal bool HasBackdropTiles => _desktopLayout.HasBackdropTiles;

	internal bool IsVisible(WidgetTiles tile) => (_desktopLayout.Visible & tile) != 0;

	internal bool NeedsRender => _desktopLayout.Visible != WidgetTiles.None ||
		!_desktopLayout.Items.IsEmpty || _requestedWidgetWallpaper;

	internal void AttachProxy(ProxyCoordinator proxy) => _proxy = proxy;

	internal void RequestWidgetVisibilityCheck()
	{
		// WinEvent and WPF callbacks must not mutate the render loop's dictionaries.
		if (Interlocked.Exchange(ref _widgetVisibilityChanged, 1) == 0) _redrawPrimaryIsland();
	}

	internal void ResetVisibilityCheck() => _nextWidgetVisibilityCheckAt = 0;

	internal bool IsOnScreen(string widgetName) =>
		_desktopWidgetVisibilityCache.TryGetValue(widgetName, out var state) && state.Seen;

	internal static bool UpdateWidgetDisplay(string key, float? scale, HashSet<string> hidden, Dictionary<string, float> scales)
	{
		if (!scale.HasValue) return hidden.Add(key);
		if (!hidden.Remove(key) && scales.TryGetValue(key, out float old) && old == scale.Value) return false;
		scales[key] = scale.Value;
		return true;
	}

	internal void RefreshVisibility(double now)
	{
		var settings = _settingsStore.Current;
		bool requested = Interlocked.Exchange(ref _widgetVisibilityChanged, 0) != 0;
		var previous = _desktopLayout.Items;
		bool changed = _desktopLayout.Update(settings.DesktopWidgets, settings.TextWidgetText, settings.ClockStyle);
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
		Span<NativeRect> fullscreen = stackalloc NativeRect[_islandWindows().Count];
		int count = 0;
		foreach (var window in _islandWindows())
			if (window.CurrentOcclusion == Occlusion.Fullscreen) fullscreen[count++] = window.Monitor.Bounds;
		foreach (ref readonly var item in _desktopLayout.Items)
		{
			string key = item.Key;
			bool visible = _widgets.IsTileVisible(key, fullscreen[..count]);
			_desktopWidgetVisibilityCache[key] = (now, visible);
			if (!UpdateWidgetDisplay(key, visible ? _getWidgetPixelScale(key) : null, _hiddenDesktopWidgets, _widgetRenderScaleByWidget))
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
		if (changed || requested) InvalidateWidgetRegions();
		if (IsVisible(WidgetTiles.DayClock | WidgetTiles.AnalogClock))
			_widgetClock.Update(DateTime.Now, settings, _desktopLayout.Items, _widgetLastRenderedAt);
	}

	internal void Render(double nowSeconds, PanelFrame panelFrame)
	{
		_widgets.WidgetPositionChanged ??= TrackDesktopWidgetPosition;
		DrainWidgetInvalidations();
		if (_traceRenderLoop) ReportWidgetActivity(nowSeconds);
		if (_desktopLayout.Visible == WidgetTiles.None || _islandWindows().Count == 0)
		{
			SuspendWidgetBackdrops();
			_widgetMusic = default;
			_desktopSchedule = default;
			ScheduleWidgetRefresh(double.PositiveInfinity);
			return;
		}

		var window = _islandWindows()[0];
		bool useLiveFrames = UpdateWidgetBackdrops(window, nowSeconds);
		bool hasMusic = (_desktopLayout.Visible & (WidgetTiles.MusicCover | WidgetTiles.MusicRecord)) != 0;
		var media = hasMusic ? _mediaSnapshot() : MediaSnapshot.Empty;
		var musicState = hasMusic ? WidgetMusicState.From(media, _mediaArtwork()) : default;
		var musicChanged = hasMusic ? musicState.ChangesSince(_widgetMusic) : WidgetTiles.None;
		bool timerRunning = IsVisible(WidgetTiles.Timer) && _focusTimer.IsRunning();
		if (musicChanged == WidgetTiles.None && (!useLiveFrames || _freshDesktopWidgetBackdrops.Count == 0) &&
			_desktopSchedule.CanWait(nowSeconds, _widgetLastRenderedAt.Count, timerRunning, _chromaOnDesktopWidgets()))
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
			var backdrop = useLiveFrames ? _desktopWidgetBackdrops.GetValueOrDefault(key) : null;
			bool newFrame = backdrop != null && _freshDesktopWidgetBackdrops.Remove(key);
			bool invalidated = newFrame || (musicChanged & tile) != 0;
			double? last = !invalidated && _widgetLastRenderedAt.TryGetValue(key, out double at) ? at : null;
			bool onChange = RefreshOnChange(tile, _widgetMediaPlaying, _chromaOnDesktopWidgets());
			if (onChange && last.HasValue) continue;
			var plan = PlanWidgetRefresh(tile, true, timerRunning, _widgetMediaPlaying, _chromaOnDesktopWidgets(),
				nowSeconds, last);
			if (plan.Draw)
			{
				float scale = _widgetRenderScaleByWidget[key];
				if (music) window.Renderer.SetMediaSnapshot(media, _mediaArtwork());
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
					nextAt = Math.Min(nextAt, nowSeconds + _scrollAwareFrameIntervalSeconds());
					continue;
				}
			}
			nextAt = Math.Min(nextAt, plan.NextAt);
		}
		_widgetMusic = musicState;
		_desktopSchedule = new DesktopSchedule(nextAt, _widgetLastRenderedAt.Count, timerRunning, _chromaOnDesktopWidgets());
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
		_invalidateWidgetName(widgetName);
		_invalidateIsland();
	}

	internal void QueueTileRefresh(WidgetTiles tile)
	{
		_queueTileInvalidations(tile);
		_desktopSchedule = default;
	}

	internal void Arrange(string? anchorTile = null)
	{
		ArrangeDesktopWidgets(anchorTile);
	}

	internal void PlaceDesktopWidget(IslandWindow window, WidgetTiles tile)
	{
		if (!WidgetListNormalizer.AllTiles.Contains(tile)) return;
		var display = WidgetTypeRules.ForDisplay(tile, _settingsStore.Current.ClockStyle);
		var picture = WidgetTypeRules.IsStandalone(display)
			? RenderDesktopWidgetTile(window, display)
			: window.Renderer.RenderWidgetPicture(tile, _buildPanelContent(_uptimeSeconds()),
				DateTimeOffset.Now, _getWidgetTileScale(window), WidgetBaseScale, default);
		if (picture is null) return;

		string name = tile.ToString();
		_widgets.BeginWidgetDrag(name, picture, window.GetIslandScreenBounds(), (x, y) =>
		{
			_settingsStore.QueueEdit(settings => PlaceWidgetOnMonitor(settings, name, x, y));
			_invalidateIsland();
		});
	}

	internal AppSettings PlaceWidgetOnMonitor(AppSettings settings, string name, double x, double y)
	{
		var newSize = EstimateWidgetRect(settings, new DesktopWidget(name, x, y));
		nint targetMonitor = _widgets.GetMonitorHandleAt(
			x + newSize.Width / 2.0, y + newSize.Height / 2.0);
		bool OnMonitor(DesktopWidget widget) => _widgets.GetWidgetMonitor(widget) == targetMonitor;
		var existing = settings.DesktopWidgets.FirstOrDefault(widget =>
			NameTagStripper.StripTag(widget.Tile) == name && OnMonitor(widget));
		string key = existing?.Tile ?? NameTagStripper.MakeUnique(settings.DesktopWidgets.Select(widget => widget.Tile), name);
		var position = WidgetPressGesture.SelectDropPoint(settings.LockDesktopWidgets,
			existing == null ? null : (existing.X, existing.Y), (x, y));
		WidgetRect placedRect = existing == null ? newSize : GetWidgetRect(settings, existing);
		if (!(settings.LockDesktopWidgets && existing != null))
		{
			nint monitor = _widgets.GetMonitorHandleAt(
				position.X + placedRect.Width / 2.0, position.Y + placedRect.Height / 2.0);
			if (!_widgets.TryGetMonitorWorkAreaDip(monitor, out WidgetRect workArea))
				_widgets.TryGetPrimaryWorkAreaDip(out workArea);
			double uiScale = _widgets.GetMonitorDpiScale(monitor) / _widgets.GetSystemDpiScaleValue();
			var others = new List<WidgetRect>();
			foreach (DesktopWidget widget in settings.DesktopWidgets)
			{
				if (widget.Tile == key || !OnMonitor(widget))
					continue;
				others.Add(GetWidgetRect(settings, widget));
			}
			var desired = WidgetSnapEngine.Clamp(
				new WidgetRect(position.X, position.Y, placedRect.Width, placedRect.Height), workArea);
			WidgetRect candidate = desired;
			if (others.Any(other => desired.Overlaps(other, 0.5)))
			{
				var free = WidgetLayoutEngine.FindFreeSpot(workArea, others, desired.Width, desired.Height,
					WidgetLayoutEngine.DefaultMargin * uiScale, 12.0 * uiScale, (desired.Left, desired.Top));
				candidate = new WidgetRect(free.X, free.Y, desired.Width, desired.Height);
			}
			else
			{
				WidgetRect snapped = WidgetSnapEngine.SnapMove(desired, workArea, others, enabled: true,
					threshold: WidgetSnapEngine.DefaultThreshold * uiScale,
					releaseThreshold: WidgetSnapEngine.DefaultReleaseThreshold * uiScale,
					gap: WidgetSnapEngine.DefaultGap * uiScale).Bounds;
				if (!others.Any(other => snapped.Overlaps(other, 0.5)))
					candidate = snapped;
			}
			position = (candidate.Left, candidate.Top);
		}
		var placed = existing == null
			? new DesktopWidget(key, position.X, position.Y, text: name == "Text" ? LabelTextNormalizer.Normalize(settings.TextWidgetText) : null)
			: existing with { X = position.X, Y = position.Y };
		var widgets = settings.DesktopWidgets.Where(widget => widget.Tile != key).ToList();
		widgets.Add(placed);
		return settings with { DesktopWidgets = widgets.AsReadOnly() };
	}

	private void RestoreDesktopWidgets()
	{
		_widgets.WidgetVisibilityChanged = RequestWidgetVisibilityCheck;
		_widgets.SyncDesktopWidgets(_settingsStore.Current.DesktopWidgets,
			widget =>
			{
				_settingsStore.QueueEdit(settings => settings with
				{
					DesktopWidgets = settings.DesktopWidgets.Select(current => current.Tile == widget.Tile
						? current with { X = widget.X, Y = widget.Y } : current).ToList().AsReadOnly()
				});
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
			(name, amount) => _postToMainThread(() => ResizeDesktopWidget(name, amount)),
			(name, drag) => _postToMainThread(() => HandleDesktopWidgetResize(name, drag)),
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
			name => _postToMainThread(() => ResetDesktopWidgetSize(name)),
			name => _postToMainThread(() => ArrangeDesktopWidgets(name)));
		InvalidateDesktopWidgetRenderCache();
		_desktopWidgetContentSignatures.Clear();
		_desktopWidgetVisibilityCache.Clear();
		_widgetRenderScaleByWidget.Clear();
		_widgetBackdropRegions = null;
		_hiddenDesktopWidgets.Clear();
		_nextWidgetVisibilityCheckAt = 0;
		ScheduleWidgetRefresh(double.PositiveInfinity);
		WallpaperGlassService.OnBackdropChanged = _redrawPrimaryIsland;
		WallpaperFrameService.OnFramesReady = _redrawPrimaryIsland;
		_invalidateIsland();
	}

	private void HandleDesktopWidgetHit(string widgetName, Hit hit)
	{
		if (_proxy.HandleDesktopHit(widgetName, hit))
			return;
		if (_islandWindows().Count == 0)
		{
			return;
		}
		switch (hit.Kind)
		{
			case IslandHit.WidgetSettings:
				_openSettings("Widgets", NameTagStripper.StripTag(widgetName) == nameof(WidgetTiles.Clock) ? "Clock" : "Widgets");
				return;
			case IslandHit.TextWidgetEdit:
				_showDesktopWidgetLabelEditor(widgetName);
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
				_handlePrimaryIslandClick(hit);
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
			_redrawPrimaryIsland();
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
				ResizeDesktopWidget(widgetName, delta);
		}
		else
		{
			ResizeDesktopWidget(widgetName, delta);
		}
	}

	private void ResizeDesktopWidget(string widgetName, int delta)
	{
		if (delta == 0 || !Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		bool hasBounds = _widgets.TryGetTileBounds(widgetName, out var bounds);
		bool hasWorkArea = _widgets.TryGetWidgetWorkAreaDip(widgetName, out WidgetRect workArea);
		double systemScale = _widgets.GetSystemDpiScaleValue();
		_settingsStore.QueueEdit(settings =>
		{
			var display = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
			DesktopWidget Resize(DesktopWidget widget)
			{
				if (widget.Tile != widgetName) return widget;
				int size = WidgetSizeRules.ResolveSize(display, widget.Size, settings.DayClockSize);
				int next = WidgetSizeRules.AdjustTileSize(display, size, delta);
				if (size == next) return widget;
				if (!hasBounds) return widget with { Size = next };
				return ResizeAroundCentre(widget, bounds.Width / systemScale, bounds.Height / systemScale,
					next / (double)size, next, hasWorkArea ? workArea : null);
			}
			return settings with { DesktopWidgets = settings.DesktopWidgets.Select(Resize).ToList().AsReadOnly() };
		});
		_invalidateIsland();
	}

	private void ResetDesktopWidgetSize(string widgetName)
	{
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		bool hasBounds = _widgets.TryGetTileBounds(widgetName, out var bounds);
		bool hasWorkArea = _widgets.TryGetWidgetWorkAreaDip(widgetName, out WidgetRect workArea);
		double systemScale = _widgets.GetSystemDpiScaleValue();
		_settingsStore.QueueEdit(settings =>
		{
			var display = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
			int defaultSize = WidgetSizeRules.ClampTileSize(display, WidgetTypeRules.DefaultSize(display, settings.DayClockSize));
			DesktopWidget Reset(DesktopWidget widget)
			{
				if (widget.Tile != widgetName) return widget;
				int current = WidgetSizeRules.ResolveSize(display, widget.Size, settings.DayClockSize);
				if (current == defaultSize) return widget with { Size = null };
				if (!hasBounds) return widget with { Size = null };
				return ResizeAroundCentre(widget, bounds.Width / systemScale, bounds.Height / systemScale,
					defaultSize / (double)current, null, hasWorkArea ? workArea : null);
			}
			return settings with { DesktopWidgets = settings.DesktopWidgets.Select(Reset).ToList().AsReadOnly() };
		});
		_invalidateIsland();
	}

	private void ArrangeDesktopWidgets(string? anchorTile)
	{
		_settingsStore.QueueEdit(settings =>
		{
			if (settings.LockDesktopWidgets || settings.DesktopWidgets.Count == 0)
				return settings;
			var rects = new Dictionary<string, WidgetRect>(StringComparer.Ordinal);
			foreach (DesktopWidget widget in settings.DesktopWidgets)
				rects[widget.Tile] = GetWidgetRect(settings, widget);
			nint? anchorMonitor = null;
			if (anchorTile != null && rects.TryGetValue(anchorTile, out WidgetRect anchorRect))
				anchorMonitor = _widgets.GetMonitorHandleAt(anchorRect.CenterX, anchorRect.CenterY);
			var positions = new Dictionary<string, WidgetLayoutPosition>(StringComparer.Ordinal);
			foreach (var group in rects.GroupBy(item =>
				_widgets.GetMonitorHandleAt(item.Value.CenterX, item.Value.CenterY)))
			{
				if (anchorMonitor.HasValue && group.Key != anchorMonitor.Value)
					continue;
				if (!_widgets.TryGetMonitorWorkAreaDip(group.Key, out WidgetRect area))
					continue;
				var items = group.Select(item => new WidgetLayoutItem(item.Key, item.Value.Width, item.Value.Height)).ToList();
				double uiScale = _widgets.GetMonitorDpiScale(group.Key) / _widgets.GetSystemDpiScaleValue();
				foreach (WidgetLayoutPosition position in WidgetLayoutEngine.Arrange(area, items,
					WidgetLayoutEngine.DefaultMargin * uiScale, WidgetLayoutEngine.DefaultGap * uiScale))
					positions[position.Key] = position;
			}
			if (positions.Count == 0)
				return settings;
			bool changed = false;
			var widgets = settings.DesktopWidgets.Select(widget =>
			{
				if (!positions.TryGetValue(widget.Tile, out WidgetLayoutPosition position) ||
					(Math.Abs(widget.X - position.X) <= 0.5 && Math.Abs(widget.Y - position.Y) <= 0.5))
					return widget;
				changed = true;
				return widget with { X = position.X, Y = position.Y };
			}).ToList().AsReadOnly();
			return changed ? settings with { DesktopWidgets = widgets } : settings;
		});
		_invalidateIsland();
	}

	private static DesktopWidget ResizeAroundCentre(DesktopWidget widget, double width, double height,
		double ratio, int? size, WidgetRect? workArea)
	{
		double newWidth = width * ratio;
		double newHeight = height * ratio;
		double x = widget.X + (width - newWidth) / 2.0;
		double y = widget.Y + (height - newHeight) / 2.0;
		if (workArea is { } area)
		{
			x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - newWidth));
			y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - newHeight));
		}
		return widget with { Size = size, X = x, Y = y };
	}

	private WidgetRect GetWidgetRect(AppSettings settings, DesktopWidget widget)
	{
		if (_widgets.TryGetTileRectDip(widget.Tile, out WidgetRect actual) &&
			actual.Width > 1 && actual.Height > 1)
			return actual;
		return EstimateWidgetRect(settings, widget);
	}

	private WidgetRect EstimateWidgetRect(AppSettings settings, DesktopWidget widget)
	{
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widget.Tile), out WidgetTiles tile))
			return new WidgetRect(widget.X, widget.Y, 225.0, 90.0);
		WidgetTiles display = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
		int size = WidgetSizeRules.ResolveSize(display, widget.Size, settings.DayClockSize);
		var (width, height) = _widgets.GetNominalWidgetSize(display, settings.ClockStyle, size, settings.DayClockSize);
		return new WidgetRect(widget.X, widget.Y, width, height);
	}

	internal static bool RefreshOnChange(WidgetTiles tile, bool mediaPlaying, bool chroma) => tile switch
	{
		WidgetTiles.Text or WidgetTiles.DayClock or WidgetTiles.AnalogClock => true,
		WidgetTiles.MusicCover or WidgetTiles.MusicRecord => !mediaPlaying && !chroma,
		_ => false
	};

	internal static double GetWidgetRefreshSeconds(WidgetTiles tile, bool isTimerRunning, bool isMediaPlaying = false) => tile switch
	{
		WidgetTiles.MusicRecord when isMediaPlaying => 1.0 / 15,
		WidgetTiles.MusicCover when isMediaPlaying => 1,
		WidgetTiles.Timer when isTimerRunning => 1,
		WidgetTiles.Stats or WidgetTiles.DayClock or WidgetTiles.AnalogClock or WidgetTiles.Proxy => 1,
		WidgetTiles.Ping => 2,
		WidgetTiles.Clock => 5,
		WidgetTiles.Website or WidgetTiles.PlayTime or WidgetTiles.ScreenTime => 30,
		WidgetTiles.Countdown or WidgetTiles.Sun or WidgetTiles.Progress => 60,
		WidgetTiles.Currency or WidgetTiles.Air => 300,
		_ => 20
	};

	internal static (bool Draw, double NextAt) PlanWidgetRefresh(WidgetTiles tile, bool visible, bool timerRunning,
		bool mediaPlaying, bool chroma, double now, double? lastRendered)
	{
		if (!visible || tile == WidgetTiles.None) return (false, double.PositiveInfinity);
		double interval = GetWidgetRefreshSeconds(tile, timerRunning, mediaPlaying);
		if (chroma && !WidgetTypeRules.IsStandalone(tile)) interval = Math.Min(interval, 61.0 / 750.0);
		if (lastRendered is double last && now < last + interval) return (false, last + interval);
		return (true, now + interval);
	}

	private void ScheduleWidgetRefresh(double nextAt)
	{
		if (_widgetWake.ChangeDelay(nextAt, _uptimeSeconds()) is not int delayMs) return;
		_widgetRefreshTimer ??= new Timer(_ =>
		{
			_widgetWake.Fired();
			if (_traceRenderLoop) Interlocked.Increment(ref _widgetTimerWakes);
			_redrawPrimaryIsland();
		}, null, Timeout.Infinite, Timeout.Infinite);
		_widgetRefreshTimer.Change(delayMs, Timeout.Infinite);
	}

	private void TrackDesktopWidgetPosition(string tile, (double X, double Y)? position)
	{
		string kind = NameTagStripper.StripTag(tile);
		if (kind != nameof(WidgetTiles.Battery) && kind != nameof(WidgetTiles.Proxy)) return;
		if (position is { } point)
		{
			float scale = GetDesktopWidgetSizeScale(tile);
			_desktopWidgetPressPositions[tile] = new SKPoint((float)(point.X / scale), (float)(point.Y / scale));
		}
		else _desktopWidgetPressPositions.TryRemove(tile, out _);
		_invalidateWidgetName(tile);
		_invalidateIsland();
	}

	internal float GetDesktopWidgetSizeScale(string widgetName)
	{
		var settings = _settingsStore.Current;
		var widget = settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		WidgetTiles tile = Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var parsed)
			? WidgetTypeRules.ForDisplay(parsed, settings.ClockStyle)
			: WidgetTiles.None;
		return WidgetSizeRules.ScaleForPercent(tile, WidgetBaseScale,
			widget?.Size ?? WidgetTypeRules.DefaultSize(tile, settings.DayClockSize));
	}

	private void HandleDesktopWidgetResize(string widgetName, ResizeDrag drag)
	{
		var settings = _settingsStore.Current;
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		tile = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
		var widget = settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		if (widget == null) return;
		int currentSize = WidgetSizeRules.ResolveSize(tile, widget.Size, settings.DayClockSize);
		if (drag.First || !_desktopWidgetResizeSizes.TryGetValue(widgetName, out int startSize))
		{
			_desktopWidgetResizeSizes[widgetName] = currentSize;
			if (drag.First) AppLogger.Log($"Widgets: {widgetName} resized by its corner from {currentSize}%");
			return;
		}

		int size = WidgetSizeRules.ScaleSizeByDelta(tile, startSize, drag.Width, drag.Height, drag.Dx, drag.Dy, drag.Snap);
		if (currentSize == size) return;
		_settingsStore.QueueEdit(current => current with
		{
			DesktopWidgets = current.DesktopWidgets.Select(item => item.Tile == widgetName ? item with { Size = size } : item)
				.ToList().AsReadOnly()
		});
		_invalidateIsland();
	}

	private TilePicture? RenderDesktopWidgetTile(IslandWindow host, WidgetTiles tile, float? pixelScale = null,
		int? sizePercent = null, string? text = null, DateTimeOffset? timestamp = null)
	{
		var settings = _settingsStore.Current;
		var now = timestamp ?? DateTimeOffset.Now;
		float scale = pixelScale ?? _getWidgetTileScale(host);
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

	private bool UpdateWidgetBackdrops(IslandWindow window, double nowSeconds)
	{
		if (!_desktopLayout.HasBackdropTiles)
		{
			SuspendWidgetBackdrops();
			return false;
		}

		string surface = _resolveEffectiveSurface(_settingsStore.Current);
		GlassBackdrop? backdrop = null;
		if (ThemePalette.UsesGlassBlur(surface) || surface == "acrylic")
		{
			_requestedWidgetWallpaper = true;
			backdrop = WallpaperGlassService.RequestBackdrop(nowSeconds);
		}
		else if (_requestedWidgetWallpaper)
		{
			SuspendWidgetBackdrops();
			_widgetLastRenderedAt.Clear();
		}
		if (!ReferenceEquals(backdrop, _desktopWidgetGlassBackdrop))
		{
			_desktopWidgetGlassBackdrop = backdrop;
			_widgetLastRenderedAt.Clear();
		}
		if (backdrop == null)
		{
			ClearWidgetGlassBackdrops();
			return false;
		}
		if (_widgetBackdropRegions == null)
		{
			// Keep the published dictionary immutable while the wallpaper worker reads it.
			_widgetBackdropRegions = GetVisibleDesktopWidgetBounds(window);
			InvalidateMovedBackdrops(_previousWidgetRegions, _widgetBackdropRegions, _desktopWidgetBackdrops,
				_freshDesktopWidgetBackdrops, _widgetLastRenderedAt);
			_previousWidgetRegions = null;
		}
		if (!WallpaperGlassService.HasLiveWallpaperFrame())
		{
			ClearWidgetGlassBackdrops();
			return false;
		}
		WallpaperFrameService.RequestFrames(_widgetBackdropRegions);
		_followingWidgetWallpaper = true;
		CacheWidgetGlassBackdrops();
		return true;
	}

	private void InvalidateWidgetRegions()
	{
		// Multiple edits or display notifications can arrive before the next draw.
		_previousWidgetRegions ??= _widgetBackdropRegions;
		_widgetBackdropRegions = null;
	}

	internal static void InvalidateMovedBackdrops(Dictionary<string, NativeRect>? previous,
		Dictionary<string, NativeRect> current, Dictionary<string, GlassBackdrop> frames,
		HashSet<string> fresh, Dictionary<string, double> rendered)
	{
		// A move on the same DPI still changes the wallpaper. A resize can keep its origin.
		if (previous == null) return;
		foreach (var (key, old) in previous)
		{
			if (current.TryGetValue(key, out var rect) && old.Left == rect.Left && old.Top == rect.Top &&
				old.Right == rect.Right && old.Bottom == rect.Bottom) continue;
			rendered.Remove(key);
			fresh.Remove(key);
			if (frames.Remove(key, out var frame)) frame.Image.Dispose();
		}
	}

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
			if (_desktopWidgetGlassBackdrop is { } wallpaper && _widgets.TryGetTileOrigin(key, out var origin))
			{
				var size = MeasureWidgetTile(window, tile);
				float pixels = scale * widgetScale;
				window.Renderer.WidgetOrigin = new SKPointI(origin.Item1, origin.Item2);
				window.Renderer.WidgetBackdrop = frame ?? WallpaperGlassService.WithRegionLuminance(wallpaper,
					SKRectI.Create(origin.Item1, origin.Item2, (int)(size.Width * pixels), (int)(size.Height * pixels)));
			}
			SKPoint? press = _desktopWidgetPressPositions.TryGetValue(key, out var position) ? position : null;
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

	private Dictionary<string, NativeRect> GetVisibleDesktopWidgetBounds(IslandWindow host)
	{
		var bounds = new Dictionary<string, NativeRect>(StringComparer.Ordinal);
		foreach (ref readonly var widget in _desktopLayout.Items)
		{
			string key = widget.Key;
			var tile = widget.Tile;
			if (tile == WidgetTiles.None || WidgetTypeRules.IsStandalone(tile) || !IsOnScreen(key) ||
				!_widgets.TryGetTileOrigin(key, out var origin)) continue;
			var size = MeasureWidgetTile(host, tile);
			float scale = _widgetRenderScaleByWidget[key] * WidgetSizeRules.ScaleForPercent(tile, WidgetBaseScale,
				widget.Size ?? WidgetSizeRules.DefaultTileSize);
			int padding = (int)(16 * scale);
			bounds[key] = new NativeRect
			{
				Left = origin.Item1 - padding,
				Top = origin.Item2 - padding,
				Right = origin.Item1 + (int)(size.Width * scale) + padding,
				Bottom = origin.Item2 + (int)(size.Height * scale) + padding
			};
		}
		return bounds;
	}

	private void CacheWidgetGlassBackdrops()
	{
		if (WallpaperFrameService.TakePendingFrames() is not { } frames) return;
		foreach (var (key, frame) in frames)
		{
			if (_desktopWidgetBackdrops.Remove(key, out var previous)) previous.Image.Dispose();
			_desktopWidgetBackdrops[key] = frame;
			_freshDesktopWidgetBackdrops.Add(key);
		}
	}

	private void SuspendWidgetBackdrops()
	{
		if (!_requestedWidgetWallpaper) return;
		_requestedWidgetWallpaper = false;
		WallpaperGlassService.MarkIdle();
		_desktopWidgetGlassBackdrop = null;
		_widgetBackdropRegions = null;
		_previousWidgetRegions = null;
		ClearWidgetGlassBackdrops();
	}

	private void ClearWidgetGlassBackdrops()
	{
		if (!_followingWidgetWallpaper) return;
		_followingWidgetWallpaper = false;
		WallpaperFrameService.StopRequestingFrames();
		foreach (var (key, cached) in _desktopWidgetBackdrops)
		{
			_widgetLastRenderedAt.Remove(key);
			cached.Image.Dispose();
		}
		_desktopWidgetBackdrops.Clear();
		_freshDesktopWidgetBackdrops.Clear();
	}

	private void InvalidateDesktopWidgetRenderCache()
	{
		_desktopSchedule = default;
		InvalidateWidgetRegions();
		_widgetLastRenderedAt.Clear();
		_desktopWidgetRenderSignatures.Clear();
	}

	private void DrainWidgetInvalidations() =>
		_drainWidgetInvalidations(name => _widgetLastRenderedAt.Remove(name));

	public void Dispose()
	{
		_widgets.WidgetVisibilityChanged -= RequestWidgetVisibilityCheck;
		_widgets.WidgetPositionChanged -= TrackDesktopWidgetPosition;
		WallpaperGlassService.OnBackdropChanged -= _redrawPrimaryIsland;
		WallpaperFrameService.OnFramesReady -= _redrawPrimaryIsland;
		_widgetRefreshTimer?.Dispose();
		_widgetRefreshTimer = null;
		SuspendWidgetBackdrops();
	}

	private struct DesktopWidgetLayout
	{
		private DesktopTile[]? _items;
		private string? _clockStyle;
		internal readonly ReadOnlySpan<DesktopTile> Items => _items;
		internal WidgetTiles Configured { get; private set; }
		internal WidgetTiles Visible { get; private set; }
		internal bool HasBackdropTiles { get; private set; }

		internal bool Update(IReadOnlyList<DesktopWidget> widgets, string? fallback = null, string? clockStyle = null)
		{
			if (widgets.Count == Items.Length && (_clockStyle == clockStyle || (Configured & WidgetTiles.Clock) == 0))
			{
				int i = 0;
				while (i < Items.Length && Items[i].Matches(widgets[i], fallback)) ++i;
				if (i == Items.Length) return false;
			}
			this = default;
			_clockStyle = clockStyle;
			_items = new DesktopTile[widgets.Count];
			for (int i = 0; i < _items.Length; ++i)
			{
				var widget = widgets[i];
				string key = widget.Tile;
				string name = NameTagStripper.StripTag(key);
				if (!Enum.TryParse(name, out WidgetTiles tile) || !WidgetListNormalizer.AllTiles.Contains(tile))
					tile = WidgetTiles.None;
				// Keep the tagged identity for placement, resolve only the rendering and refresh policy.
				_items[i] = new(key, WidgetTypeRules.ForDisplay(tile, clockStyle), widget.X, widget.Y, widget.Size,
					tile == WidgetTiles.Text ? widget.Text ?? fallback : null);
				if (Enum.GetName(tile) == name) Configured |= tile;
			}
			return true;
		}

		// The window host owns placement. Size and label edits only need a new picture.
		internal readonly bool InvalidateEdits(ReadOnlySpan<DesktopTile> previous, Dictionary<string, double> rendered)
		{
			if (previous.Length != Items.Length) return true;
			for (int i = 0; i < Items.Length; i++)
			{
				ref readonly var old = ref previous[i];
				ref readonly var item = ref Items[i];
				if (item.Key != old.Key || item.X != old.X || item.Y != old.Y) return true;
				if (item.Tile != old.Tile || item.Text != old.Text || item.Size != old.Size) rendered.Remove(item.Key);
			}
			return false;
		}

		internal void UpdateVisibility(Dictionary<string, (double At, bool Seen)> visibility)
		{
			Visible = WidgetTiles.None;
			HasBackdropTiles = false;
			foreach (ref readonly var item in Items)
			{
				if (item.Tile == WidgetTiles.None || !visibility.TryGetValue(item.Key, out var state) || !state.Seen) continue;
				Visible |= item.Tile;
				HasBackdropTiles |= !WidgetTypeRules.IsStandalone(item.Tile);
			}
		}
	}

	private readonly record struct DesktopTile(string Key, WidgetTiles Tile, double X, double Y, int? Size, string? Text)
	{
		internal bool Matches(DesktopWidget widget, string? fallback) => Key == widget.Tile && X == widget.X &&
			Y == widget.Y && Size == widget.Size && (Tile != WidgetTiles.Text || Text == (widget.Text ?? fallback));
	}

	// Both standalone clocks show minutes. Sample local time on the existing visibility probe
	// so a time-zone change or a backwards adjustment also refreshes every copy.
	private struct WidgetClockCache
	{
		private (long Minute, int Size, string Color, string Style, TimeFormatMode Mode) _key;

		internal void Update(DateTime localTime, AppSettings settings, ReadOnlySpan<DesktopTile> items,
			Dictionary<string, double> rendered)
		{
			var key = (localTime.Ticks / TimeSpan.TicksPerMinute, settings.DayClockSize, settings.DayClockColor,
				settings.DayClockStyle, TimeFormatSetting.TimeFormatMode);
			if (key == _key) return;
			_key = key;
			foreach (ref readonly var item in items)
				if (item.Tile is WidgetTiles.DayClock or WidgetTiles.AnalogClock) rendered.Remove(item.Key);
		}
	}

	private readonly record struct WidgetMusicState(bool Session, string Title, string Artist, bool Playing,
		int ArtworkVersion, SKImage? Artwork, bool Next, bool Previous, TimeSpan Duration, TimeSpan PausedPosition)
	{
		internal static WidgetMusicState From(MediaSnapshot media, SKImage? artwork) =>
			new(media.HasSession, media.Title, media.Artist, media.IsPlaying, media.ArtworkVersion, artwork,
				media.CanSkipNext, media.CanSkipPrevious, media.Timeline.Duration,
				media.IsPlaying || !media.Timeline.HasDuration ? default : media.Timeline.Position);

		internal WidgetTiles ChangesSince(in WidgetMusicState previous)
		{
			if (this == previous) return WidgetTiles.None;
			// Only the cover draws a progress bar. A paused record keeps its last angle.
			if (!Playing && this with { PausedPosition = previous.PausedPosition, Duration = previous.Duration } == previous)
				return WidgetTiles.MusicCover;
			return WidgetTiles.MusicCover | WidgetTiles.MusicRecord;
		}
	}

	// Render-thread invalidations remove the affected key. Between scheduling passes no other
	// code inserts keys, so any removal (including scroll and click) breaks the fast path.
	private readonly record struct DesktopSchedule(double NextAt, int RenderedCount, bool Running, bool Chroma)
	{
		internal bool CanWait(double now, int renderedCount, bool timerRunning, bool chroma) =>
			now < NextAt && renderedCount == RenderedCount && timerRunning == Running && chroma == Chroma;
	}

	private sealed class WidgetWakeSchedule
	{
		private double _deadline = double.PositiveInfinity;
		private int _posted;

		internal void Fired() => Interlocked.Exchange(ref _posted, 1);

		internal int? ChangeDelay(double nextAt, double now)
		{
			// A one-shot can fire just before the deadline. Re-arm even when the deadline didn't change.
			if (nextAt == _deadline && Volatile.Read(ref _posted) == 0) return null;
			Interlocked.Exchange(ref _posted, 0);
			_deadline = nextAt;
			return double.IsFinite(nextAt) ? Math.Max(1, (int)Math.Ceiling((nextAt - now) * 1000)) : Timeout.Infinite;
		}
	}
}
