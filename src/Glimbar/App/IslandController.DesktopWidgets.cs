using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Formatting;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private Task<TilePicture?> RenderWidgetTileAsync(WidgetTiles tile)
	{
		var preview = new TaskCompletionSource<TilePicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
		PostToMainThread(() =>
		{
			try
			{
				IslandWindow window = IslandWindow;
				if (tile == WidgetTiles.Photos)
				{
					PhotoFolderLoader.LoadNextPhotoIfDue(true, _settings.PhotosFolder);
				}
				preview.SetResult(window.Renderer.RenderWidgetPicture(tile, BuildPanelContent(_uptimeStopwatch.Elapsed.TotalSeconds), DateTimeOffset.Now, GetWidgetTileScale(window)));
			}
			catch (Exception exception)
			{
				AppLogger.Log("Widget preview: " + exception.Message);
				preview.SetResult(null);
			}
		});
		return preview.Task;
	}

	private void PlaceDesktopWidget(IslandWindow window, WidgetTiles tile)
	{
		if (!WidgetListNormalizer.AllTiles.Contains(tile)) return;
		var display = WidgetTypeRules.ForDisplay(tile, _settings.ClockStyle);
		var picture = WidgetTypeRules.IsStandalone(display)
			? RenderDesktopWidgetTile(window, display)
			: window.Renderer.RenderWidgetPicture(tile, BuildPanelContent(_uptimeStopwatch.Elapsed.TotalSeconds),
				DateTimeOffset.Now, GetWidgetTileScale(window), _widgetBaseScale, default);
		if (picture is null) return;

		string name = tile.ToString();
		IslandWindowHost.BeginWidgetDrag(name, picture, window.GetIslandScreenBounds(), (x, y) =>
		{
			_pendingSettingsUpdates.Enqueue(settings => PlaceWidgetOnMonitor(settings, name, x, y));
			InvalidateIsland();
		});
	}

	internal static AppSettings PlaceWidgetOnMonitor(AppSettings settings, string name, double x, double y)
	{
		var newSize = EstimateWidgetRect(settings, new DesktopWidget(name, x, y));
		nint targetMonitor = IslandWindowHost.GetMonitorHandleAt(
			x + newSize.Width / 2.0, y + newSize.Height / 2.0);
		bool OnMonitor(DesktopWidget widget) => IslandWindowHost.GetWidgetMonitor(widget) == targetMonitor;
		var existing = settings.DesktopWidgets.FirstOrDefault(widget =>
			NameTagStripper.StripTag(widget.Tile) == name && OnMonitor(widget));
		string key = existing?.Tile ?? NameTagStripper.MakeUnique(settings.DesktopWidgets.Select(widget => widget.Tile), name);
		var position = WidgetPressGesture.SelectDropPoint(settings.LockDesktopWidgets,
			existing == null ? null : (existing.X, existing.Y), (x, y));
		WidgetRect placedRect = existing == null ? newSize : GetWidgetRect(settings, existing);
		if (!(settings.LockDesktopWidgets && existing != null))
		{
			nint monitor = IslandWindowHost.GetMonitorHandleAt(
				position.X + placedRect.Width / 2.0, position.Y + placedRect.Height / 2.0);
			if (!IslandWindowHost.TryGetMonitorWorkAreaDip(monitor, out WidgetRect workArea))
				IslandWindowHost.TryGetPrimaryWorkAreaDip(out workArea);
			double uiScale = IslandWindowHost.GetMonitorDpiScale(monitor) / IslandWindowHost.GetSystemDpiScaleValue();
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
		IslandWindowHost.WidgetVisibilityChanged = RequestWidgetVisibilityCheck;
		IslandWindowHost.SyncDesktopWidgets(_settings.DesktopWidgets,
			widget =>
			{
				_pendingSettingsUpdates.Enqueue(settings => settings with
				{
					DesktopWidgets = settings.DesktopWidgets.Select(current => current.Tile == widget.Tile
						? current with { X = widget.X, Y = widget.Y } : current).ToList().AsReadOnly()
				});
				RequestWidgetVisibilityCheck();
			},
			name =>
			{
				AppLogger.Log($"Widgets: {name} taken off the desktop");
				_pendingSettingsUpdates.Enqueue(settings => settings with
				{
					DesktopWidgets = settings.DesktopWidgets.Where(widget => widget.Tile != name).ToList().AsReadOnly()
				});
				InvalidateIsland();
			},
			(name, hit) => PostToMainThread(() => HandleDesktopWidgetHit(name, hit)),
			(name, delta) => PostToMainThread(() => ResizeWidgetByDelta(name, delta)),
			(name, amount) => PostToMainThread(() => ResizeDesktopWidget(name, amount)),
			(name, drag) => PostToMainThread(() => HandleDesktopWidgetResize(name, drag)),
			color => PostToMainThread(() =>
			{
				_pendingSettingsUpdates.Enqueue(settings => settings with { DayClockColor = DatePartFormatter.NormalizeColor(color) });
				InvalidateIsland();
			}),
			style => PostToMainThread(() =>
			{
				_pendingSettingsUpdates.Enqueue(settings => settings with { DayClockStyle = DatePartFormatter.NormalizeStyle(style) });
				InvalidateIsland();
			}),
			locked =>
			{
				_pendingSettingsUpdates.Enqueue(settings => settings with { LockDesktopWidgets = locked });
				InvalidateIsland();
			},
			name => PostToMainThread(() => ResetDesktopWidgetSize(name)),
			name => PostToMainThread(() => ArrangeDesktopWidgets(name)));
		InvalidateDesktopWidgetRenderCache();
		_desktopWidgetContentSignatures.Clear();
		_desktopWidgetVisibilityCache.Clear();
		_widgetRenderScaleByWidget.Clear();
		_widgetBackdropRegions = null;
		_hiddenDesktopWidgets.Clear();
		_nextWidgetVisibilityCheckAt = 0;
		ScheduleWidgetRefresh(double.PositiveInfinity);
		WallpaperGlassService.OnBackdropChanged = RedrawPrimaryIsland;
		WallpaperFrameService.OnFramesReady = RedrawPrimaryIsland;
		InvalidateIsland();
	}

	private void HandleDesktopWidgetHit(string widgetName, Hit hit)
	{
		if (hit.Kind is IslandHit.ProxyMode or IslandHit.ProxyList or IslandHit.ProxyNode
			or IslandHit.ProxyDelay or IslandHit.ProxyRetry or IslandHit.ProxySettings or IslandHit.ProxyScroll)
		{
			HandleDesktopProxyHit(widgetName, hit);
			return;
		}
		if (_islandWindows.Count == 0)
		{
			return;
		}
		switch (hit.Kind)
		{
			case IslandHit.WidgetSettings:
				OpenSettingsSection("Widgets", NameTagStripper.StripTag(widgetName) == nameof(WidgetTiles.Clock) ? "Clock" : "Widgets");
				return;
			case IslandHit.TextWidgetEdit:
				ShowDesktopWidgetLabelEditor(widgetName);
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
				HandleIslandClick(IslandWindow, hit, 0f, 0f);
				_widgetLastRenderedAt.Remove(widgetName);
				InvalidateIsland();
				return;
		}
		AppLogger.Log($"Desktop widget {widgetName}: {hit.Kind} is not a widget's button");
	}

	private int GetTodoItemCount() => _settings.Todos.Count;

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
			RedrawPrimaryIsland();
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
			if (!HandleDesktopProxyWheel(widgetName, delta))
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
		bool hasBounds = IslandWindowHost.TryGetTileBounds(widgetName, out var bounds);
		bool hasWorkArea = IslandWindowHost.TryGetWidgetWorkAreaDip(widgetName, out WidgetRect workArea);
		double systemScale = IslandWindowHost.GetSystemDpiScaleValue();
		_pendingSettingsUpdates.Enqueue(settings =>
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
		InvalidateIsland();
	}

	private void ResetDesktopWidgetSize(string widgetName)
	{
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		bool hasBounds = IslandWindowHost.TryGetTileBounds(widgetName, out var bounds);
		bool hasWorkArea = IslandWindowHost.TryGetWidgetWorkAreaDip(widgetName, out WidgetRect workArea);
		double systemScale = IslandWindowHost.GetSystemDpiScaleValue();
		_pendingSettingsUpdates.Enqueue(settings =>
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
		InvalidateIsland();
	}

	private void ArrangeDesktopWidgets(string? anchorTile)
	{
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			if (settings.LockDesktopWidgets || settings.DesktopWidgets.Count == 0)
				return settings;
			var rects = new Dictionary<string, WidgetRect>(StringComparer.Ordinal);
			foreach (DesktopWidget widget in settings.DesktopWidgets)
				rects[widget.Tile] = GetWidgetRect(settings, widget);
			nint? anchorMonitor = null;
			if (anchorTile != null && rects.TryGetValue(anchorTile, out WidgetRect anchorRect))
				anchorMonitor = IslandWindowHost.GetMonitorHandleAt(anchorRect.CenterX, anchorRect.CenterY);
			var positions = new Dictionary<string, WidgetLayoutPosition>(StringComparer.Ordinal);
			foreach (var group in rects.GroupBy(item =>
				IslandWindowHost.GetMonitorHandleAt(item.Value.CenterX, item.Value.CenterY)))
			{
				if (anchorMonitor.HasValue && group.Key != anchorMonitor.Value)
					continue;
				if (!IslandWindowHost.TryGetMonitorWorkAreaDip(group.Key, out WidgetRect area))
					continue;
				var items = group.Select(item => new WidgetLayoutItem(item.Key, item.Value.Width, item.Value.Height)).ToList();
				double uiScale = IslandWindowHost.GetMonitorDpiScale(group.Key) / IslandWindowHost.GetSystemDpiScaleValue();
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
		InvalidateIsland();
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

	private static WidgetRect GetWidgetRect(AppSettings settings, DesktopWidget widget)
	{
		if (IslandWindowHost.TryGetTileRectDip(widget.Tile, out WidgetRect actual) &&
			actual.Width > 1 && actual.Height > 1)
			return actual;
		return EstimateWidgetRect(settings, widget);
	}

	private static WidgetRect EstimateWidgetRect(AppSettings settings, DesktopWidget widget)
	{
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widget.Tile), out WidgetTiles tile))
			return new WidgetRect(widget.X, widget.Y, 225.0, 90.0);
		WidgetTiles display = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
		int size = WidgetSizeRules.ResolveSize(display, widget.Size, settings.DayClockSize);
		var (width, height) = IslandWindowHost.GetNominalWidgetSize(display, settings.ClockStyle, size, settings.DayClockSize);
		return new WidgetRect(widget.X, widget.Y, width, height);
	}
}
