using System;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetSizeRules
{
	public const int MinTileSize = 60;
	public const int MaxTileSize = 220;
	public const int DefaultTileSize = 100;
	public const int SizeStep = 10;
	public const int DragSnapStep = 5;
	public const double CornerHitRadius = 28;

	public static int ResolveSize(WidgetTiles tiles, int? explicitSize, int seed) =>
		ClampTileSize(tiles, explicitSize ?? WidgetTypeRules.DefaultSize(tiles, seed));

	public static int ClampTileSize(WidgetTiles tiles, int size) => WidgetTypeRules.IsStandalone(tiles)
		? DatePartFormatter.ClampSize(size) : Math.Clamp(size, MinTileSize, MaxTileSize);

	public static int AdjustTileSize(WidgetTiles tiles, int size, int steps)
	{
		if (WidgetTypeRules.IsStandalone(tiles)) return DatePartFormatter.AdjustSize(size, steps);
		int nearest = (int)Math.Round((double)ClampTileSize(tiles, size) / SizeStep);
		return ClampTileSize(tiles, (nearest + steps) * SizeStep);
	}

	public static bool IsNearCorner(double x, double y, double right, double bottom)
	{
		double horizontal = right - x, vertical = bottom - y;
		return right >= CornerHitRadius && bottom >= CornerHitRadius && horizontal >= 0 && vertical >= 0 &&
			horizontal <= CornerHitRadius && vertical <= CornerHitRadius;
	}

	public static int ScaleSizeByDelta(WidgetTiles tiles, int baseSize, double width, double height, double dx, double dy,
		bool snap = true)
	{
		double diagonalSquared = width * width + height * height;
		if (width <= 0 || height <= 0 || diagonalSquared <= 0) return baseSize;
		// Project the dragged corner onto the original diagonal to keep the aspect ratio.
		double scale = (width * (width + dx) + height * (height + dy)) / diagonalSquared;
		double raw = baseSize * Math.Max(0.05, scale);
		int size = snap
			? (int)Math.Round(raw / DragSnapStep) * DragSnapStep
			: (int)Math.Round(raw);
		return ClampTileSize(tiles, size);
	}

	public static float ScaleForPercent(WidgetTiles tiles, float baseValue, int sizePercent) =>
		baseValue * ClampTileSize(tiles, sizePercent) / 100f;
}
