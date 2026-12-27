using System;
using System.Collections.Generic;
using Glimbar.App.Features.Capture;
using Glimbar.App.Runtime;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Widgets;

internal sealed class DesktopWidgetBackdropCache
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly WidgetWindowManager _widgets;
	private readonly float _widgetBaseScale;
	private readonly Dictionary<string, GlassBackdrop> _desktopWidgetBackdrops = new Dictionary<string, GlassBackdrop>(StringComparer.Ordinal);
	private readonly HashSet<string> _freshDesktopWidgetBackdrops = new HashSet<string>(StringComparer.Ordinal);
	private GlassBackdrop? _desktopWidgetGlassBackdrop;
	private bool _requestedWidgetWallpaper, _followingWidgetWallpaper;
	private Dictionary<string, NativeRect>? _widgetBackdropRegions;
	private Dictionary<string, NativeRect>? _previousWidgetRegions;
	private Action? _redraw;

	internal DesktopWidgetBackdropCache(
		RuntimeSettingsStore settingsStore,
		WidgetWindowManager widgets,
		float widgetBaseScale)
	{
		_settingsStore = settingsStore;
		_widgets = widgets;
		_widgetBaseScale = widgetBaseScale;
	}

	internal bool RequestedWallpaper => _requestedWidgetWallpaper;

	internal bool HasFreshFrames => _freshDesktopWidgetBackdrops.Count != 0;

	internal GlassBackdrop? WallpaperBackdrop => _desktopWidgetGlassBackdrop;

	internal GlassBackdrop? GetFrame(string key) => _desktopWidgetBackdrops.GetValueOrDefault(key);

	internal bool ConsumeFresh(string key) => _freshDesktopWidgetBackdrops.Remove(key);

	internal void Subscribe(Action redraw)
	{
		Unsubscribe();
		_redraw = redraw;
		WallpaperGlassService.OnBackdropChanged += redraw;
		WallpaperFrameService.OnFramesReady = redraw;
	}

	internal void Unsubscribe()
	{
		if (_redraw is not { } redraw) return;
		WallpaperGlassService.OnBackdropChanged -= redraw;
		WallpaperFrameService.OnFramesReady -= redraw;
		_redraw = null;
	}

	internal bool Update(IslandWindow window, double nowSeconds, CardRecorderCoordinator cardRecorder,
		in DesktopWidgetLayout layout, Dictionary<string, (double At, bool Seen)> visibility,
		Dictionary<string, float> renderScales, Dictionary<string, double> lastRendered)
	{
		if (!layout.HasBackdropTiles)
		{
			Suspend(lastRendered);
			return false;
		}

		string surface = cardRecorder.ResolveEffectiveSurface(_settingsStore.Current);
		GlassBackdrop? backdrop = null;
		if (ThemePalette.UsesGlassBlur(surface) || surface == "acrylic")
		{
			_requestedWidgetWallpaper = true;
			backdrop = WallpaperGlassService.RequestBackdrop(nowSeconds);
		}
		else if (_requestedWidgetWallpaper)
		{
			Suspend(lastRendered);
			lastRendered.Clear();
		}
		if (!ReferenceEquals(backdrop, _desktopWidgetGlassBackdrop))
		{
			_desktopWidgetGlassBackdrop = backdrop;
			lastRendered.Clear();
		}
		if (backdrop == null)
		{
			ClearWidgetGlassBackdrops(lastRendered);
			return false;
		}
		if (_widgetBackdropRegions == null)
		{
			// Keep the published dictionary immutable while the wallpaper worker reads it.
			_widgetBackdropRegions = GetVisibleDesktopWidgetBounds(window, layout, visibility, renderScales);
			InvalidateMovedBackdrops(_previousWidgetRegions, _widgetBackdropRegions, _desktopWidgetBackdrops,
				_freshDesktopWidgetBackdrops, lastRendered);
			_previousWidgetRegions = null;
		}
		if (!WallpaperGlassService.HasLiveWallpaperFrame())
		{
			ClearWidgetGlassBackdrops(lastRendered);
			return false;
		}
		WallpaperFrameService.RequestFrames(_widgetBackdropRegions);
		_followingWidgetWallpaper = true;
		CacheWidgetGlassBackdrops();
		return true;
	}

	internal void InvalidateRegions()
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

	private Dictionary<string, NativeRect> GetVisibleDesktopWidgetBounds(IslandWindow host,
		in DesktopWidgetLayout layout, Dictionary<string, (double At, bool Seen)> visibility,
		Dictionary<string, float> renderScales)
	{
		var bounds = new Dictionary<string, NativeRect>(StringComparer.Ordinal);
		foreach (ref readonly var widget in layout.Items)
		{
			string key = widget.Key;
			var tile = widget.Tile;
			if (tile == WidgetTiles.None || WidgetTypeRules.IsStandalone(tile) ||
				!visibility.TryGetValue(key, out var state) || !state.Seen ||
				!_widgets.TryGetTileOrigin(key, out var origin)) continue;
			var size = host.Renderer.GetWidgetSize(tile, _settingsStore.Current.Todos.Count);
			float scale = renderScales[key] * WidgetSizeRules.ScaleForPercent(tile, _widgetBaseScale,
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

	internal void Suspend(Dictionary<string, double> lastRendered)
	{
		if (!_requestedWidgetWallpaper) return;
		_requestedWidgetWallpaper = false;
		WallpaperGlassService.MarkIdle();
		_desktopWidgetGlassBackdrop = null;
		_widgetBackdropRegions = null;
		_previousWidgetRegions = null;
		ClearWidgetGlassBackdrops(lastRendered);
	}

	private void ClearWidgetGlassBackdrops(Dictionary<string, double> lastRendered)
	{
		if (!_followingWidgetWallpaper) return;
		_followingWidgetWallpaper = false;
		WallpaperFrameService.StopRequestingFrames();
		foreach (var (key, cached) in _desktopWidgetBackdrops)
		{
			lastRendered.Remove(key);
			cached.Image.Dispose();
		}
		_desktopWidgetBackdrops.Clear();
		_freshDesktopWidgetBackdrops.Clear();
	}
}
