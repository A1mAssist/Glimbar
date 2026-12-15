using Glimbar.App;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;

namespace Glimbar.Tests;

public sealed class WebPinTests
{
	[Fact]
	public async Task CancelledFetchDoesNotTryFallbackIcons()
	{
		using var cancellation = new CancellationTokenSource();
		cancellation.Cancel();
		var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			SiteLogoCache.FetchLargerIconAsync("https://example.invalid/", 0, cancellation.Token));
		Assert.Equal(cancellation.Token, error.CancellationToken);
	}

	[Fact]
	public void TileRefreshKeepsCustomOrderAndAlwaysEndsWithAddSite()
	{
		using var cache = new PinnedWebTileCache();
		var hiddenKey = BrowserChromeController.BuiltInSites.First().Key;
		var first = new WebPin("Alpha", "https://a.example/");
		var second = new WebPin("Beta", "https://b.example/");
		cache.Refresh([first, second], [hiddenKey]);
		Assert.DoesNotContain(cache.Tiles, tile => tile.Site.Key == hiddenKey);
		Assert.Equal(new[] { first.Url, second.Url }, cache.Tiles.Where(tile => tile.Pinned).Select(tile => tile.Site.Url));
		Assert.Same(BrowserChromeController.AddSite, cache.Tiles[^1].Site);
		Assert.Equal(0, cache.GetIconSize(first));
		cache.Refresh([second], []);
		Assert.Contains(cache.Tiles, tile => tile.Site.Key == hiddenKey);
		Assert.Single(cache.Tiles, tile => tile.Pinned);
	}

	[Fact]
	public void HiddenBuiltInSiteIsRestoredWithoutAddingACustomPin()
	{
		var before = new AppSettings { HiddenWebSites = ["youtube", "spotify"] };
		var after = IslandController.PinWebSite(before, new WebPin("Video", "https://youtube.com/watch?v=1"));
		Assert.Equal(["spotify"], after.HiddenWebSites);
		Assert.Empty(after.WebPins);
		Assert.Equal(["youtube", "spotify"], before.HiddenWebSites);
	}

	[Fact]
	public void ReplacingOneAddressRetainsOtherPinsAndPreviousSnapshot()
	{
		var first = new WebPin("First", "https://example.org/a");
		var other = new WebPin("Other", "https://example.org/b");
		var before = new AppSettings { WebPins = [first, other] };
		var replacement = first with { Name = "Updated" };
		var after = IslandController.PinWebSite(before, replacement);
		Assert.Equal([other, replacement], after.WebPins);
		Assert.Equal([first, other], before.WebPins);
	}

	[Theory]
	[InlineData("https://www.example.org/article/?page=1#comments", true)]
	[InlineData("https://example.org/article?page=2", false)]
	[InlineData("https://example.org/Article?page=1", false)]
	[InlineData("https://music.example.org/player", true)]
	[InlineData("file:///music.example.org", false)]
	[InlineData("relative", false)]
	public void BuiltInsMatchByHostAndCustomPinsByPage(string url, bool expected)
	{
		Assert.Equal(expected, BrowserUrlMatcher.IsKnownUrl(url,
			["http://example.org/article?page=1"], ["https://music.example.org/"]));
	}
}
