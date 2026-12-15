using System.Collections.Specialized;
using System.Text.Json;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class WindowsPlatformDispatchTests
{
	[Theory]
	[InlineData(SKEncodedOrigin.TopLeft, 2, 1, false)]
	[InlineData(SKEncodedOrigin.RightTop, 1, 2, false)]
	[InlineData(SKEncodedOrigin.BottomRight, 2, 1, true)]
	[InlineData(SKEncodedOrigin.LeftBottom, 1, 2, true)]
	public void PhotoRotationKeepsBothPixelsAndTheExpectedOrientation(
		SKEncodedOrigin origin, int width, int height, bool reversed)
	{
		using var source = new SKBitmap(2, 1);
		source.SetPixel(0, 0, SKColors.Red);
		source.SetPixel(1, 0, SKColors.Blue);

		using var image = PhotoFolderLoader.ApplyOrientation(source, origin);
		using var pixels = SKBitmap.FromImage(image);

		Assert.Equal((width, height), (pixels.Width, pixels.Height));
		Assert.Equal(reversed ? SKColors.Blue : SKColors.Red, pixels.GetPixel(0, 0));
		Assert.Equal(reversed ? SKColors.Red : SKColors.Blue, pixels.GetPixel(width - 1, height - 1));
	}

	[Fact]
	public void QuerySkipsUnnamedKeysAndAcceptsMixedCaseFields()
	{
		using var endpoint = new NotifyEndpointServer();
		var query = new NameValueCollection { { null, "ignored" }, { "TiTLe", "Query" }, { "body", null } };
		var titles = new List<string>();
		endpoint.NotificationRequested += notice => titles.Add(notice.Title);

		Assert.Null(endpoint.DispatchNotification("/notify", query, null));
		Assert.Null(endpoint.DispatchNotification("/notify", query, """{"title":"Body"}"""));
		Assert.Equal("title or body required", endpoint.DispatchNotification("/notify", query, "{}"));
		Assert.Equal("title or body required", endpoint.DispatchNotification("/notify", query, ""));
		Assert.Equal(["Query", "Body"], titles);
	}

	[Fact]
	public void TileAndWebsiteNeverFallBackToQueryWhenJsonIsPresent()
	{
		using var endpoint = new NotifyEndpointServer();
		var query = new NameValueCollection { ["site"] = "ytmusic", ["id"] = "build", ["value"] = "ok" };
		var sites = new List<string>();
		var tiles = new List<TilePayload>();
		endpoint.WebsiteOpenRequested += sites.Add;
		endpoint.TileReceived += tiles.Add;

		Assert.Null(endpoint.DispatchNotification("/web", query, null));
		Assert.NotNull(endpoint.DispatchNotification("/web", query, """{"site":"spotify"}"""));
		Assert.Equal("ytmusic", Assert.Single(sites));
		Assert.Null(endpoint.DispatchNotification("/tile", query, null));
		Assert.Equal("id plus title or value required", endpoint.DispatchNotification("/tile", query, "{}"));
		Assert.Null(endpoint.DispatchNotification("/tile", query, """{"id":"build","remove":true}"""));
		Assert.Collection(tiles, tile => Assert.Equal("ok", tile.Value), tile => Assert.True(tile.Remove));
	}

	[Fact]
	public void ShelfRequiresAnExistingAbsolutePathFromTheSelectedSource()
	{
		using var endpoint = new NotifyEndpointServer();
		string path = typeof(WindowsPlatformDispatchTests).Assembly.Location;
		var query = new NameValueCollection { ["path"] = path };
		var paths = new List<string>();
		endpoint.ShelfPathReceived += paths.Add;

		Assert.Null(endpoint.DispatchNotification("/shelf", query, null));
		Assert.NotNull(endpoint.DispatchNotification("/shelf", query, """{"path":"relative"}"""));
		Assert.NotNull(endpoint.DispatchNotification("/shelf", query, """{"path":null}"""));
		Assert.Null(endpoint.DispatchNotification("/shelf", query, JsonSerializer.Serialize(new { path })));
		Assert.Equal([path, path], paths);
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(10, 32644)]
	[InlineData(11, 32644)]
	[InlineData(12, 32645)]
	[InlineData(13, 32642)]
	[InlineData(14, 32643)]
	[InlineData(15, 32645)]
	[InlineData(16, 32643)]
	[InlineData(17, 32642)]
	public void WidgetResizeCursorMatchesEveryEdgeAndCorner(int edge, int cursor) =>
		Assert.Equal(cursor, DesktopWidgetWindow.ResizeCursorId(edge));

	[Fact]
	public void CompletedChecksFollowUrlsWhenSettingsChangeInFlight()
	{
		var added = new SiteStatus(new Uri("https://new.invalid"), []);
		var removed = new SiteStatus(new Uri("https://old.invalid"), []);
		var kept = new SiteStatus(new Uri("https://kept.invalid"), []);
		var oldCheck = new SiteCheck(false, null, null, DateTimeOffset.UnixEpoch);
		var newCheck = new SiteCheck(true, 200, 10, DateTimeOffset.UnixEpoch.AddSeconds(30));
		var current = kept.AddCheck(oldCheck);

		var result = WebsiteWidgetService.MergeResults([current, added], [removed, kept], [oldCheck, newCheck]);

		Assert.Equal([oldCheck, newCheck], result[0].Checks);
		Assert.Same(added, result[1]);
		Assert.Single(current.Checks);
	}
}
