using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class TileBoardTests
{
	private static TilePayload Payload(string id) => new(id, id, "", "", null, TileState.Neutral, 600, false, false);

	[Fact]
	public void RefreshKeepsPositionAndEvictionPrefersFirstOfTheOldestTiles()
	{
		var now = DateTimeOffset.UnixEpoch;
		var board = TileBoard.Empty;
		for (int i = 0; i < 8; i++) board = board.Upsert(Payload($"tile{i}"), now);
		var refreshed = board.Upsert(Payload("tile0"), now.AddSeconds(1));
		var full = refreshed.Upsert(Payload("tile8"), now.AddSeconds(2));
		Assert.Equal(8, full.Count);
		Assert.Equal(now, board.Tiles[0].UpdatedAt);
		Assert.Equal(now.AddSeconds(1), refreshed.Tiles[0].UpdatedAt);
		Assert.Equal(new[] { "tile0", "tile2", "tile3", "tile4", "tile5", "tile6", "tile7", "tile8" }, full.Tiles.Select(tile => tile.Id));
	}

	[Fact]
	public void ExpiryIsInclusiveAndRefreshExtendsLifetime()
	{
		var now = DateTimeOffset.UnixEpoch;
		var board = TileBoard.Empty.Upsert(Payload("ci"), now).Upsert(Payload("live"), now)
			.Upsert(Payload("live"), now.AddSeconds(1));
		Assert.Same(board, board.RemoveExpired(now.AddSeconds(600).AddTicks(-1)));
		Assert.Equal("live", Assert.Single(board.RemoveExpired(now.AddSeconds(600)).Tiles).Id);
		Assert.Empty(board.RemoveExpired(now.AddSeconds(601)).Tiles);
	}
}
