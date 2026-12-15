using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Tests;

public sealed class CoreWidgetBehaviorTests
{
	private static readonly Uri Page = new("https://example.org/app/index.html");

	[Fact]
	public void PageIconsPreferTouchIconsAndDecodeRelativeLinks()
	{
		const string html = """
            <link rel='shortcut ICON' href='../a.png?x=1&amp;y=2' sizes='bad 32X64 16x16'>
            <link rel='apple-touch-icon-precomposed' href='touch.png'>
            <link rel='icon' href='icon.ico'>
            <link rel='icon' href='/bad.SVG?x=1'>
            <link rel='icon' type='image/svg+xml' href='no.png'>
            <link rel='icon' href='data:image/png;base64,abc'>
            <link rel='icon' href='file:///a.png'>
            <link rel='manifest'><link rel='manifest' href='app.webmanifest'>
            """;
		var icons = FaviconSelector.SelectFromHtml(html, Page);
		Assert.Equal([2180, 1032, 1016], icons.Select(icon => icon.Score));
		Assert.Equal([180, 32, 0], icons.Select(icon => icon.Size));
		Assert.Equal("https://example.org/a.png?x=1&y=2", icons[1].Url.AbsoluteUri);
		Assert.Equal(new Uri(Page, "app.webmanifest"), FaviconSelector.FindManifestUri(html, Page));
	}

	[Theory]
	[InlineData("[]")]
	[InlineData("null")]
	[InlineData("{\"icons\":false}")]
	[InlineData("{\"icons\":[null, 42, {\"src\":3}]}")]
	[InlineData("{")]
	public void InvalidManifestLeavesPageFallbackAvailable(string manifest)
	{
		Assert.Empty(FaviconSelector.SelectFromManifest(manifest, Page));
		Assert.Equal(["/apple-touch-icon.png", "/favicon.ico"], FaviconSelector.GetFallbackIcons(Page).Select(x => x.Url.AbsolutePath));
	}

	[Fact]
	public void ManifestScoresPreferOrdinaryIconsAndCapSizeBonus()
	{
		var icons = FaviconSelector.SelectFromManifest("""
            {"icons":[{"src":"a.png","sizes":"512x512","purpose":"maskable"},
                      {"src":"b.png","sizes":"1024x1024"},{"src":"file:///bad.png"}]}
            """, Page);
		Assert.Equal([2012, 2011], icons.Select(icon => icon.Score));
		Assert.Equal(new Uri(Page, "b.png"), icons[0].Url);
	}

	[Fact]
	public void NightLightIgnoresStaleObservationAndReconcilesTheNextRead()
	{
		var tracker = new NightLightStateTracker();
		tracker.Apply(true, 100);
		Assert.True(tracker.Update(new(false, 40), false, 150, 99));
		Assert.True(tracker.Update(new(false, 41), false, 150, 100));
		Assert.True(tracker.Update(new(false, 41), false, 151, 101));
		Assert.False(tracker.Update(new(false, 42), false, 152, 102));
		Assert.True(tracker.Update(new(false, 43), true, 153, 103));
		Assert.False(NightLightStateTracker.Resolve(new(true, 20), false, 21));
		Assert.True(NightLightStateTracker.Resolve(new(true, 20), false, 20));
	}

	[Theory]
	[InlineData("state 0 0 101")]
	[InlineData("state 0 true")]
	[InlineData("state 1 0 -1")]
	[InlineData("state 1 1 2 3")]
	[InlineData("state\t1 1")]
	[InlineData(null)]
	public void InvalidStateIsRejected(string? line) => Assert.Null(VolumeControlProtocol.TryParseToggle(line));

	[Fact]
	public void ControlProtocolRoundTripsAndClampsLevels()
	{
		Assert.Equal((true, false, (int?)100), VolumeControlProtocol.TryParseToggle(VolumeControlProtocol.FormatToggle(true, false, 120)));
		Assert.Equal((false, true, (int?)null), VolumeControlProtocol.TryParseToggle(" state  0 1 "));
		Assert.Equal(0, VolumeControlProtocol.TryParseStrength(VolumeControlProtocol.FormatStrength(-4)));
		Assert.Equal("hello world", VolumeControlProtocol.TryParseNote(VolumeControlProtocol.PrefixNote("hello\r\nworld")));
	}

	[Fact]
	public void ValidListsPreserveIdentityAndBadEntriesAreFiltered()
	{
		string[] original = ["one", "two"];
		Assert.Same(original, FileListPolicy.FilterOrFallback(original, Array.Empty<string>()));
		Assert.Equal(["one"], FileListPolicy.FilterOrFallback<string>([null, "one", ""], [], s => s.Length > 0));
		Assert.Same(original, FileListPolicy.FilterOrFallback(null, original));
		Assert.False(AumidParser.HasSupportedExtension(null));
		Assert.True(AumidParser.HasSupportedExtension(@"C:\icons\app.PNG"));
		Assert.False(AumidParser.HasSupportedExtension(@"C:\icons\..\app.PNG"));
	}
}
