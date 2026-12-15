using Glimbar.App;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class WebPinPortTests
{
	[Fact]
	public void TwoLocalServicesOnTheSamePathCanBothBePinned()
	{
		var first = new WebPin("One", "http://localhost:5173/demo?p=1");
		var second = new WebPin("Two", "http://localhost:3000/demo?p=1");
		var settings = IslandController.PinWebSite(new AppSettings(), first);
		bool IsPinned(string url) => BrowserUrlMatcher.IsKnownUrl(url, settings.WebPins.Select(pin => pin.Url), []);
		Assert.False(IsPinned(second.Url));
		settings = IslandController.PinWebSite(settings, second);
		Assert.Equal([first, second], settings.WebPins);
		Assert.True(IsPinned("http://localhost:5173/demo/?p=1#fragment"));
		Assert.True(IsPinned(second.Url));
		Assert.False(IsPinned("http://localhost/demo?p=1"));
	}

	[Fact]
	public void DefaultPortsAndBuiltInHostMatchingArePreserved()
	{
		Assert.True(BrowserUrlMatcher.IsKnownUrl("https://www.example.org:443/a/", ["http://example.org:80/a"], []));
		Assert.False(BrowserUrlMatcher.IsKnownUrl("https://example.org:80/a", ["https://example.org/a"], []));
		const string builtIn = "https://example.org/";
		const string candidate = "http://www.example.org:3000/different";
		Assert.True(BrowserUrlMatcher.IsKnownUrl(candidate, [], [builtIn]));
		Assert.Equal("music", BrowserUrlMatcher.FindBuiltInKey(candidate, [("music", builtIn)]));
	}
}
