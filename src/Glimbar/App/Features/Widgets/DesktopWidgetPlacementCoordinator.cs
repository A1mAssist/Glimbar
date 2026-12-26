using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Runtime;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Widgets;

internal sealed class DesktopWidgetPlacementCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly WidgetWindowManager _widgets;
	private readonly WidgetCoordinator _widgetCoordinator;
	private readonly Action _invalidateIsland;
	private readonly float _widgetBaseScale;
	private readonly Dictionary<string, int> _desktopWidgetResizeSizes = new Dictionary<string, int>(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, SKPoint> _desktopWidgetPressPositions = new ConcurrentDictionary<string, SKPoint>();

	internal DesktopWidgetPlacementCoordinator(
		RuntimeSettingsStore settingsStore,
		WidgetWindowManager widgets,
		WidgetCoordinator widgetCoordinator,
		Action invalidateIsland,
		float widgetBaseScale)
	{
		_settingsStore = settingsStore;
		_widgets = widgets;
		_widgetCoordinator = widgetCoordinator;
		_invalidateIsland = invalidateIsland;
		_widgetBaseScale = widgetBaseScale;
	}

	internal void PlaceDesktopWidget(IslandWindow window, WidgetTiles tile, Func<WidgetTiles, TilePicture?> renderPicture)
	{
		if (!WidgetListNormalizer.AllTiles.Contains(tile)) return;
		var picture = renderPicture(tile);
		if (picture is null) return;

		string name = tile.ToString();
		_widgets.BeginWidgetDrag(name, picture, window.GetIslandScreenBounds(), (x, y) =>
		{
			bool altDown = (Win32NativeApi.GetAsyncKeyState(0x12) & 0x8000) != 0;
			_settingsStore.QueueEdit(settings => PlaceWidgetOnMonitor(settings, name, x, y, altDown));
			_invalidateIsland();
		});
	}

	internal void CommitPosition(DesktopWidget widget)
	{
		_settingsStore.QueueEdit(settings => settings with
		{
			DesktopWidgets = settings.DesktopWidgets.Select(current => current.Tile == widget.Tile
				? current with { X = widget.X, Y = widget.Y } : current).ToList().AsReadOnly()
		});
	}

	internal AppSettings PlaceWidgetOnMonitor(AppSettings settings, string name, double x, double y, bool altDown = false)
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
			WidgetRect candidate = WidgetPlacementEngine.ResolveDrop(
				new WidgetRect(position.X, position.Y, placedRect.Width, placedRect.Height),
				workArea,
				others,
				uiScale, settings.SnapDesktopWidgets && !altDown);
			position = (candidate.Left, candidate.Top);
		}
		var placed = existing == null
			? new DesktopWidget(key, position.X, position.Y, text: name == "Text" ? LabelTextNormalizer.Normalize(settings.TextWidgetText) : null)
			: existing with { X = position.X, Y = position.Y };
		var widgets = settings.DesktopWidgets.Where(widget => widget.Tile != key).ToList();
		widgets.Add(placed);
		return settings with { DesktopWidgets = widgets.AsReadOnly() };
	}

	internal void ResizeDesktopWidget(string widgetName, int delta)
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
				return DesktopWidgetPolicy.ResizeAroundCentre(widget, bounds.Width / systemScale, bounds.Height / systemScale,
					next / (double)size, next, hasWorkArea ? workArea : null);
			}
			return settings with { DesktopWidgets = settings.DesktopWidgets.Select(Resize).ToList().AsReadOnly() };
		});
		_invalidateIsland();
	}

	internal void ResetDesktopWidgetSize(string widgetName)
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
				return DesktopWidgetPolicy.ResizeAroundCentre(widget, bounds.Width / systemScale, bounds.Height / systemScale,
					defaultSize / (double)current, null, hasWorkArea ? workArea : null);
			}
			return settings with { DesktopWidgets = settings.DesktopWidgets.Select(Reset).ToList().AsReadOnly() };
		});
		_invalidateIsland();
	}

	internal void ArrangeDesktopWidgets(string? anchorTile)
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

	internal void TrackDesktopWidgetPosition(string tile, (double X, double Y)? position)
	{
		string kind = NameTagStripper.StripTag(tile);
		if (kind != nameof(WidgetTiles.Battery) && kind != nameof(WidgetTiles.Proxy)) return;
		if (position is { } point)
		{
			float scale = GetDesktopWidgetSizeScale(tile);
			_desktopWidgetPressPositions[tile] = new SKPoint((float)(point.X / scale), (float)(point.Y / scale));
		}
		else _desktopWidgetPressPositions.TryRemove(tile, out _);
		_widgetCoordinator.InvalidateWidgetName(tile);
		_invalidateIsland();
	}

	internal SKPoint? GetPressPosition(string widgetName) =>
		_desktopWidgetPressPositions.TryGetValue(widgetName, out var position) ? position : null;

	internal float GetDesktopWidgetSizeScale(string widgetName)
	{
		var settings = _settingsStore.Current;
		var widget = settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		WidgetTiles tile = Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var parsed)
			? WidgetTypeRules.ForDisplay(parsed, settings.ClockStyle)
			: WidgetTiles.None;
		return WidgetSizeRules.ScaleForPercent(tile, _widgetBaseScale,
			widget?.Size ?? WidgetTypeRules.DefaultSize(tile, settings.DayClockSize));
	}

	internal void HandleDesktopWidgetResize(string widgetName, ResizeDrag drag)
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
}
