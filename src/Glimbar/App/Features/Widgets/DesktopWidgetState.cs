using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Media;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Widgets;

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

internal readonly record struct DesktopTile(string Key, WidgetTiles Tile, double X, double Y, int? Size, string? Text)
{
	internal bool Matches(DesktopWidget widget, string? fallback) => Key == widget.Tile && X == widget.X &&
		Y == widget.Y && Size == widget.Size && (Tile != WidgetTiles.Text || Text == (widget.Text ?? fallback));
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

internal sealed class WidgetWakeSchedule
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
