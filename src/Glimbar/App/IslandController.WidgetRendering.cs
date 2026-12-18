using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Glimbar.App.Features.Proxy;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Glimbar.Platform.Graphics;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool _requestedWidgetWallpaper, _followingWidgetWallpaper;
	private Dictionary<string, NativeRect>? _widgetBackdropRegions;
	private Dictionary<string, NativeRect>? _previousWidgetRegions;
	private WidgetMusicState _widgetMusic;
	private DesktopSchedule _desktopSchedule;
	private int _widgetTimerWakes, _widgetDraws, _widgetSubmissions;
	private double _nextWidgetReportAt;

	internal readonly record struct WidgetMusicState(bool Session, string Title, string Artist, bool Playing,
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
	internal readonly record struct DesktopSchedule(double NextAt, int RenderedCount, bool Running, bool Chroma)
	{
		internal bool CanWait(double now, int renderedCount, bool timerRunning, bool chroma) =>
			now < NextAt && renderedCount == RenderedCount && timerRunning == Running && chroma == Chroma;
	}

	private void ReportWidgetActivity(double now)
	{
		if (now < _nextWidgetReportAt) return;
		int wakes = Interlocked.Exchange(ref _widgetTimerWakes, 0);
		if (_settings.DesktopWidgets.Count > 0 || wakes > 0 || _widgetDraws > 0)
			AppLogger.Log($"widgets: {wakes} timer wakes, {_widgetDraws} draws, {_widgetSubmissions} pictures submitted");
		_widgetDraws = _widgetSubmissions = 0;
		_nextWidgetReportAt = now + 10;
	}

	private void RenderDesktopWidgets(double nowSeconds, PanelFrame panelFrame)
	{
		WindowServices.Widgets.WidgetPositionChanged ??= TrackDesktopWidgetPosition;
		DrainWidgetInvalidations();
		if (TraceRenderLoop) ReportWidgetActivity(nowSeconds);
		if (_desktopLayout.Visible == WidgetTiles.None || _islandWindows.Count == 0)
		{
			SuspendWidgetBackdrops();
			_widgetMusic = default;
			_desktopSchedule = default;
			ScheduleWidgetRefresh(double.PositiveInfinity);
			return;
		}

		var window = IslandWindow;
		bool useLiveFrames = UpdateWidgetBackdrops(window, nowSeconds);
		bool hasMusic = (_desktopLayout.Visible & (WidgetTiles.MusicCover | WidgetTiles.MusicRecord)) != 0;
		var media = hasMusic ? _mediaSession.Snapshot : MediaSnapshot.Empty;
		var musicState = hasMusic ? WidgetMusicState.From(media, _mediaArtwork) : default;
		var musicChanged = hasMusic ? musicState.ChangesSince(_widgetMusic) : WidgetTiles.None;
		bool timerRunning = IsDesktopWidgetVisible(WidgetTiles.Timer) && _focusTimer.IsRunning();
		if (musicChanged == WidgetTiles.None && (!useLiveFrames || _freshDesktopWidgetBackdrops.Count == 0) &&
			_desktopSchedule.CanWait(nowSeconds, _widgetLastRenderedAt.Count, timerRunning, _chromaOnDesktopWidgets))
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
			if (tile == WidgetTiles.None || !IsDesktopWidgetOnScreen(key)) continue;
			bool music = tile is WidgetTiles.MusicCover or WidgetTiles.MusicRecord;
			var backdrop = useLiveFrames ? _desktopWidgetBackdrops.GetValueOrDefault(key) : null;
			bool newFrame = backdrop != null && _freshDesktopWidgetBackdrops.Remove(key);
			bool invalidated = newFrame || (musicChanged & tile) != 0;
			double? last = !invalidated && _widgetLastRenderedAt.TryGetValue(key, out double at) ? at : null;
			bool onChange = RefreshOnChange(tile, _widgetMediaPlaying, _chromaOnDesktopWidgets);
			if (onChange && last.HasValue) continue;
			var plan = PlanWidgetRefresh(tile, true, timerRunning, _widgetMediaPlaying, _chromaOnDesktopWidgets,
				nowSeconds, last);
			if (plan.Draw)
			{
				float scale = _widgetRenderScaleByWidget[key];
				if (music) window.Renderer.SetMediaSnapshot(media, _mediaArtwork);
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
					nextAt = Math.Min(nextAt, nowSeconds + GetScrollAwareFrameIntervalSeconds());
					continue;
				}
			}
			nextAt = Math.Min(nextAt, plan.NextAt);
		}
		_widgetMusic = musicState;
		_desktopSchedule = new(nextAt, _widgetLastRenderedAt.Count, timerRunning, _chromaOnDesktopWidgets);
		ScheduleWidgetRefresh(nextAt);
	}

	private bool UpdateWidgetBackdrops(IslandWindow window, double nowSeconds)
	{
		if (!_desktopLayout.HasBackdropTiles)
		{
			SuspendWidgetBackdrops();
			return false;
		}

		string surface = ResolveEffectiveSurface(_settings);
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
				ProxyDesktopViewState proxy = _proxyCoordinator.GetDesktopState(key);
				content = content with { ProxyListOpen = proxy.ListOpen, ProxyScroll = proxy.Scroll };
			}
			float widgetScale = WidgetSizeRules.ScaleForPercent(tile, _widgetBaseScale,
				widget.Size ?? WidgetSizeRules.DefaultTileSize);
			if (_desktopWidgetGlassBackdrop is { } wallpaper && WindowServices.Widgets.TryGetTileOrigin(key, out var origin))
			{
				var size = MeasureWidgetTile(window, tile);
				float pixels = scale * widgetScale;
				window.Renderer.WidgetOrigin = new SKPointI(origin.Item1, origin.Item2);
				window.Renderer.WidgetBackdrop = frame ?? WallpaperGlassService.WithRegionLuminance(wallpaper,
					SKRectI.Create(origin.Item1, origin.Item2, (int)(size.Width * pixels), (int)(size.Height * pixels)));
			}
			SKPoint? press = _desktopWidgetPressPositions.TryGetValue(key, out var position) ? position : null;
			var view = new DesktopView(press, _desktopWidgetRowCounts.GetValueOrDefault(key));
			if (TraceRenderLoop) _widgetDraws++;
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
		int size = widget.Size ?? WidgetTypeRules.DefaultSize(tile, _settings.DayClockSize);
		string signature = $"{value}|{size}|{_settings.DayClockColor}|{_settings.DayClockStyle}|{scale}";
		if (_desktopWidgetRenderSignatures.GetValueOrDefault(key) == signature) return true;
		try
		{
			if (TraceRenderLoop) _widgetDraws++;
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
		WindowServices.Widgets.PublishTilePicture(key, picture);
		if (TraceRenderLoop) _widgetSubmissions++;
	}

	private Dictionary<string, NativeRect> GetVisibleDesktopWidgetBounds(IslandWindow host)
	{
		var bounds = new Dictionary<string, NativeRect>(StringComparer.Ordinal);
		foreach (ref readonly var widget in _desktopLayout.Items)
		{
			string key = widget.Key;
			var tile = widget.Tile;
			if (tile == WidgetTiles.None || WidgetTypeRules.IsStandalone(tile) || !IsDesktopWidgetOnScreen(key) ||
				!WindowServices.Widgets.TryGetTileOrigin(key, out var origin)) continue;
			var size = MeasureWidgetTile(host, tile);
			float scale = _widgetRenderScaleByWidget[key] * WidgetSizeRules.ScaleForPercent(tile, _widgetBaseScale,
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

	private void ClearDesktopWidgets()
	{
		_pendingSettingsUpdates.Enqueue(settings => settings with { DesktopWidgets = [] });
		InvalidateIsland();
	}

	internal void DrainWidgetInvalidations()
	{
		while (_desktopWidgetInvalidationQueue.TryDequeue(out var name))
			_widgetLastRenderedAt.Remove(name);
	}

	private void InvalidateWidgetTileCache(WidgetTiles tile)
	{
		// Service callbacks can run on worker threads. Only the render loop mutates its cache.
		QueueWidgetRefresh(_settings.DesktopWidgets, tile, _desktopWidgetInvalidationQueue);
	}

	internal static void QueueWidgetRefresh(IReadOnlyList<DesktopWidget> widgets, WidgetTiles tile,
		System.Collections.Concurrent.ConcurrentQueue<string> invalidations)
	{
		string name = tile.ToString();
		foreach (var widget in widgets)
			if (NameTagStripper.StripTag(widget.Tile) == name) invalidations.Enqueue(widget.Tile);
	}

	private void DisposeWidgetServices()
	{
		WindowServices.Widgets.WidgetVisibilityChanged -= RequestWidgetVisibilityCheck;
		WindowServices.Widgets.WidgetPositionChanged -= TrackDesktopWidgetPosition;
		WallpaperGlassService.OnBackdropChanged -= RedrawPrimaryIsland;
		WallpaperFrameService.OnFramesReady -= RedrawPrimaryIsland;
		_widgetRefreshTimer?.Dispose();
		_photoFolderLoader?.Dispose();
		SuspendWidgetBackdrops();
	}
}
