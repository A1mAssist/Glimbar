using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public sealed class TileBoard
{
	public const int MaximumTiles = 8;
	public static readonly TileBoard Empty = new([]);
	private readonly Tile[] _tiles;

	private TileBoard(Tile[] tiles) => _tiles = tiles;

	public IReadOnlyList<Tile> Tiles => _tiles;
	public int Count => _tiles.Length;

	public TileBoard Upsert(TilePayload payload, DateTimeOffset now)
	{
		if (payload.Remove) return RemoveById(payload.Id);
		var tile = new Tile(payload.Id, payload.Title, payload.Value, payload.Detail, payload.Progress,
			payload.State, now, now.AddSeconds(payload.TtlSeconds));
		int index = Array.FindIndex(_tiles, current => current.Id == payload.Id);
		if (index >= 0)
		{
			var updated = (Tile[])_tiles.Clone();
			updated[index] = tile;
			return new TileBoard(updated);
		}
		if (Count < MaximumTiles) return new TileBoard([.. _tiles, tile]);

		int oldest = 0;
		for (int i = 1; i < Count; i++)
			if (_tiles[i].UpdatedAt < _tiles[oldest].UpdatedAt) oldest = i;
		return new TileBoard([.. _tiles.Where((_, i) => i != oldest), tile]);
	}

	public TileBoard RemoveById(string tileId) => _tiles.Any(tile => tile.Id == tileId)
		? new TileBoard(_tiles.Where(tile => tile.Id != tileId).ToArray()) : this;

	public TileBoard RemoveExpired(DateTimeOffset now) => _tiles.Any(tile => tile.ExpiresAt <= now)
		? new TileBoard(_tiles.Where(tile => tile.ExpiresAt > now).ToArray()) : this;
}
