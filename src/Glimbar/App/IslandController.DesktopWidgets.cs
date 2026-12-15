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
			nint monitor = IslandWindowHost.GetMonitorHandleAt(x, y);
			_pendingSettingsUpdates.Enqueue(settings => PlaceWidgetOnMonitor(settings, name, x, y,
				widget => IslandWindowHost.GetWidgetMonitor(widget) == monitor));
			InvalidateIsland();
		});
	}

	internal static AppSettings PlaceWidgetOnMonitor(AppSettings settings, string name, double x, double y,
		Func<DesktopWidget, bool> onMonitor)
	{
		var existing = settings.DesktopWidgets.FirstOrDefault(widget =>
			NameTagStripper.StripTag(widget.Tile) == name && onMonitor(widget));
		string key = existing?.Tile ?? NameTagStripper.MakeUnique(settings.DesktopWidgets.Select(widget => widget.Tile), name);
		var position = WidgetPressGesture.SelectDropPoint(settings.LockDesktopWidgets,
			existing == null ? null : (existing.X, existing.Y), (x, y));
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
			});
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
		else
		{
			ResizeDesktopWidget(widgetName, delta);
		}
	}

	private void ResizeDesktopWidget(string widgetName, int delta)
	{
		if (delta == 0 || !Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		bool hasBounds = IslandWindowHost.TryGetTileBounds(widgetName, out var bounds);
		double inverseDpi = IslandWindowHost.GetDpiScaleInverse();
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			var display = WidgetTypeRules.ForDisplay(tile, settings.ClockStyle);
			DesktopWidget Resize(DesktopWidget widget)
			{
				if (widget.Tile != widgetName) return widget;
				int size = WidgetSizeRules.ResolveSize(display, widget.Size, settings.DayClockSize);
				int next = WidgetSizeRules.AdjustTileSize(display, size, delta);
				if (size == next || !hasBounds) return widget with { Size = next };
				// Grow around the centre of the widget, in device-independent pixels.
				double adjustment = (1 - (double)next / size) * inverseDpi / 2;
				return widget with { Size = next, X = widget.X + bounds.Width * adjustment, Y = widget.Y + bounds.Height * adjustment };
			}
			return settings with { DesktopWidgets = settings.DesktopWidgets.Select(Resize).ToList().AsReadOnly() };
		});
		InvalidateIsland();
	}
}
