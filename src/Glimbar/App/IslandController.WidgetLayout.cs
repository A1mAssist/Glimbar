using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	// These caches belong to one controller's render thread. The settings editor can replace a
	// selection or edit a list in place, so keep the input values separately from the result.
	internal struct WidgetSelectionCache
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

	internal readonly record struct DesktopTile(string Key, WidgetTiles Tile, double X, double Y, int? Size, string? Text)
	{
		internal bool Matches(DesktopWidget widget, string? fallback) => Key == widget.Tile && X == widget.X &&
			Y == widget.Y && Size == widget.Size && (Tile != WidgetTiles.Text || Text == (widget.Text ?? fallback));
	}

	internal struct DesktopWidgetLayout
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

	// Both standalone clocks show minutes. Sample local time on the existing visibility probe
	// so a time-zone change or a backwards adjustment also refreshes every copy.
	internal struct WidgetClockCache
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
}
