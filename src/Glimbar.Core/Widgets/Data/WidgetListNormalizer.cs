using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetListNormalizer
{
	public const int MaxTiles = 4;

	public static readonly IReadOnlyList<WidgetTiles> AllTiles = Array.AsReadOnly<WidgetTiles>(
	[
		WidgetTiles.Date,
		WidgetTiles.Timer,
		WidgetTiles.Weather,
		WidgetTiles.Stats,
		WidgetTiles.Clock,
		WidgetTiles.Todo,
		WidgetTiles.Photos,
		WidgetTiles.Battery,
		WidgetTiles.PlainWeather,
		WidgetTiles.Text,
		WidgetTiles.Note,
		WidgetTiles.Countdown,
		WidgetTiles.Calculator,
		WidgetTiles.Currency,
		WidgetTiles.Website,
		WidgetTiles.Ping,
		WidgetTiles.PlayTime,
		WidgetTiles.ScreenTime,
		WidgetTiles.Air,
		WidgetTiles.Sun,
		WidgetTiles.Progress,
		WidgetTiles.MusicCover,
		WidgetTiles.MusicRecord,
		WidgetTiles.Proxy
	]);

	public static IReadOnlyList<WidgetTiles> Parse(IReadOnlyList<string>? names, WidgetTiles defaultTiles)
	{
		if (names is null)
		{
			return FromFlags(defaultTiles);
		}
		var tiles = new List<WidgetTiles>();
		foreach (string name in names)
		{
			if (!Enum.TryParse(name, ignoreCase: true, out WidgetTiles tile) || !AllTiles.Contains(tile) || tiles.Contains(tile))
			{
				continue;
			}
			tiles.Add(tile);
			if (tiles.Count == MaxTiles)
			{
				break;
			}
		}
		return tiles;
	}

	public static IReadOnlyList<string> Format(IReadOnlyList<WidgetTiles> tiles) =>
		tiles.Select(tile => tile.ToString()).ToList().AsReadOnly();

	public static IReadOnlyList<WidgetTiles> Toggle(IReadOnlyList<WidgetTiles> tiles, WidgetTiles tile)
	{
		if (!AllTiles.Contains(tile)) return tiles;
		if (tiles.Contains(tile))
		{
			return tiles.Where(existing => existing != tile).ToList().AsReadOnly();
		}
		return tiles.Count >= MaxTiles ? tiles : Array.AsReadOnly<WidgetTiles>([.. tiles, tile]);
	}

	public static IReadOnlyList<WidgetTiles> FromFlags(WidgetTiles flags) =>
		AllTiles.Where(tile => flags.HasFlag(tile)).Take(MaxTiles).ToList().AsReadOnly();
}
