using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Widgets.Data;

public readonly record struct WidgetLayoutItem(string Key, double Width, double Height);

public readonly record struct WidgetLayoutPosition(string Key, double X, double Y);

public static class WidgetLayoutEngine
{
	public const double DefaultMargin = 24.0;
	public const double DefaultGap = 16.0;

	public static IReadOnlyList<WidgetLayoutPosition> Arrange(WidgetRect area, IReadOnlyList<WidgetLayoutItem> items,
		double margin = DefaultMargin, double gap = DefaultGap)
	{
		if (items.Count == 0)
			return Array.Empty<WidgetLayoutPosition>();

		double widest = Math.Max(1.0, items.Max(item => item.Width));
		double edge = Math.Min(margin, Math.Max(0.0, (area.Width - widest) / 2.0));
		double availableWidth = Math.Max(1.0, area.Width - edge * 2.0);
		var rows = new List<(List<WidgetLayoutItem> Items, double Width, double Height)>();
		foreach (WidgetLayoutItem item in items)
		{
			if (rows.Count == 0 || rows[^1].Width + gap + item.Width > availableWidth)
				rows.Add(([item], item.Width, item.Height));
			else
			{
				var row = rows[^1];
				row.Items.Add(item);
				rows[^1] = (row.Items, row.Width + gap + item.Width, Math.Max(row.Height, item.Height));
			}
		}

		double totalHeight = rows.Sum(row => row.Height) + gap * Math.Max(0, rows.Count - 1);
		double availableHeight = Math.Max(0.0, area.Height - edge * 2.0);
		double effectiveGap = gap;
		if (rows.Count > 1 && totalHeight > availableHeight)
		{
			double heights = rows.Sum(row => row.Height);
			effectiveGap = Math.Max(0.0, Math.Min(gap, (availableHeight - heights) / (rows.Count - 1)));
			totalHeight = heights + effectiveGap * (rows.Count - 1);
		}
		if (rows.Count == 1 && rows[0].Height > availableHeight)
			edge = Math.Min(edge, Math.Max(0.0, (area.Height - rows[0].Height) / 2.0));

		var positions = new List<WidgetLayoutPosition>(items.Count);
		double y = area.Top + edge;
		foreach (var row in rows)
		{
			double rowWidth = row.Width;
			double x = Math.Max(area.Left + edge, area.Right - edge - rowWidth);
			if (rowWidth > availableWidth)
				x = area.Left;
			double rowBottomLimit = area.Bottom - row.Height;
			double placedY = Math.Min(y, Math.Max(area.Top, rowBottomLimit));
			foreach (WidgetLayoutItem item in row.Items)
			{
				double placedX = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - item.Width));
				positions.Add(new WidgetLayoutPosition(item.Key, placedX, placedY));
				x += item.Width + effectiveGap;
			}
			y = placedY + row.Height + effectiveGap;
		}
		return positions;
	}

	public static (double X, double Y) FindFreeSpot(WidgetRect area, IReadOnlyList<WidgetRect> occupied,
		double width, double height, double margin = DefaultMargin, double gap = DefaultGap,
		(double X, double Y)? preferred = null)
	{
		double horizontalEdge = Math.Min(margin, Math.Max(0.0, (area.Width - width) / 2.0));
		double verticalEdge = Math.Min(margin, Math.Max(0.0, (area.Height - height) / 2.0));
		double left = area.Left + horizontalEdge;
		double right = Math.Max(left, area.Right - horizontalEdge - width);
		double top = area.Top + verticalEdge;
		double bottom = Math.Max(top, area.Bottom - verticalEdge - height);
		var candidates = new List<(double X, double Y)>();
		candidates.Add((right, top));
		for (double y = top; y <= bottom + 0.01; y += height + gap)
		{
			for (double x = right; x >= left - 0.01; x -= width + gap)
				candidates.Add((x, y));
		}
		foreach (WidgetRect other in occupied)
		{
			candidates.Add((other.Left - gap - width, other.Top));
			candidates.Add((other.Right + gap, other.Top));
			candidates.Add((other.Left, other.Bottom + gap));
			candidates.Add((other.Right - width, other.Bottom + gap));
			candidates.Add((other.Left, other.Top - gap - height));
			candidates.Add((other.Right - width, other.Top - gap - height));
			candidates.Add((area.Right - horizontalEdge - width, other.Bottom + gap));
			candidates.Add((area.Left + horizontalEdge, other.Bottom + gap));
		}

		(double X, double Y)? best = null;
		IEnumerable<(double X, double Y)> ordered = candidates
			.Select(point => (X: Math.Clamp(point.X, area.Left, Math.Max(area.Left, area.Right - width)),
				Y: Math.Clamp(point.Y, area.Top, Math.Max(area.Top, area.Bottom - height))))
			.Distinct();
		ordered = preferred is { } target
			? ordered.OrderBy(point => Math.Pow(point.X - target.X, 2) + Math.Pow(point.Y - target.Y, 2))
			: ordered.OrderBy(point => point.Y).ThenByDescending(point => point.X);
		foreach (var candidate in ordered)
		{
			if (candidate.X < area.Left - 0.01 || candidate.Y < area.Top - 0.01 ||
				candidate.X + width > area.Right + 0.01 || candidate.Y + height > area.Bottom + 0.01)
				continue;
			bool overlaps = occupied.Any(other =>
				candidate.X < other.Right + gap - 0.01 &&
				candidate.X + width > other.Left - gap + 0.01 &&
				candidate.Y < other.Bottom + gap - 0.01 &&
				candidate.Y + height > other.Top - gap + 0.01);
			if (overlaps)
				continue;
			best = candidate;
			break;
		}
		return best ?? (area.Left + horizontalEdge, area.Top + verticalEdge);
	}

	public static (double Width, double Height) EstimateSize(WidgetTiles tile, int sizePercent = WidgetSizeRules.DefaultTileSize,
		int dayClockSize = WidgetSizeRules.DefaultTileSize, string? clockStyle = null)
	{
		tile = WidgetTypeRules.ForDisplay(tile, clockStyle);
		int size = WidgetSizeRules.ResolveSize(tile, sizePercent, dayClockSize);
		double scale = size / 100.0;
		return tile switch
		{
			WidgetTiles.MusicCover => (245.0 * scale, 245.0 * scale),
			WidgetTiles.MusicRecord => (375.0 * scale, 160.0 * scale),
			WidgetTiles.DayClock => (250.0 * scale, 165.0 * scale),
			WidgetTiles.AnalogClock => (186.0 * scale, 186.0 * scale),
			WidgetTiles.PlainWeather => (250.0 * scale, 135.0 * scale),
			WidgetTiles.Text => (280.0 * scale, 100.0 * scale),
			WidgetTiles.Todo => (225.0 * scale, 145.0 * scale),
			WidgetTiles.Proxy => (340.0 * scale, 260.0 * scale),
			_ => (225.0 * scale, 90.0 * scale)
		};
	}
}
