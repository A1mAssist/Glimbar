using Glimbar.Core.Widgets;

namespace Glimbar.Core.Formatting;

public static class WidgetTypeRules
{
	// Clock is the only selectable tile. Standalone faces use their own drawing and sizing rules.
	public static string NormalizeClockStyle(string? style) => style is "analog" or "date" ? style : "world";

	public static WidgetTiles ForDisplay(WidgetTiles tile, string? clockStyle) => tile != WidgetTiles.Clock ? tile : clockStyle switch
	{
		"analog" => WidgetTiles.AnalogClock,
		"date" => WidgetTiles.DayClock,
		_ => WidgetTiles.Clock
	};

	public static bool IsStandalone(WidgetTiles tile) =>
		tile is WidgetTiles.DayClock or WidgetTiles.AnalogClock or WidgetTiles.PlainWeather or WidgetTiles.Text;

	public static bool IsStandalone(string name, string? clockStyle = null) => name == nameof(WidgetTiles.Clock)
		? IsStandalone(ForDisplay(WidgetTiles.Clock, clockStyle))
		: name is nameof(WidgetTiles.PlainWeather) or nameof(WidgetTiles.Text);

	public static int DefaultSize(WidgetTiles tile, int dayClockSize) =>
		tile == WidgetTiles.DayClock ? dayClockSize : DatePartFormatter.DefaultTileSize;
}
