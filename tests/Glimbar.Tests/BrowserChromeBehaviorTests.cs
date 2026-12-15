using Glimbar.Core.Clipboard;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class BrowserChromeBehaviorTests
{
	[Theory]
	[InlineData("   ", "")]
	[InlineData("   about.example/path  ", "https://about.example/path")]
	[InlineData("  http://example.org:8080  ", "http://example.org:8080")]
	[InlineData("video.music a&b", "https://www.google.com/search?q=video.music%20a%26b")]
	[InlineData("test", "https://www.google.com/search?q=test")]
	public void Address_SeparatesExplicitUrlsHostsAndSearches(string input, string expected)
	{
		Assert.Equal(expected, BrowserChromeController.ResolveAddress(input));
	}

	[Theory]
	[InlineData("https://music.youtube.com/watch?v=a%2Fb", "https://player.glimbar/video.html?v=a%2Fb&t=37")]
	[InlineData("https://www.youtube.com/shorts/abc", "https://player.glimbar/video.html?v=abc&t=37")]
	[InlineData("https://player.glimbar/video.html?v=abc&t=11", "https://www.youtube.com/watch?v=abc&t=11s")]
	[InlineData("https://player.glimbar/video.html?v=abc", "https://www.youtube.com/watch?v=abc&t=0s")]
	[InlineData("https://www.youtube.com/watch", null)]
	[InlineData("https://example.org/watch?v=abc", null)]
	public void VideoMode_PreservesTimeAndFallsBackToPictureInPicture(string input, string? expected)
	{
		Assert.Equal(expected, BrowserChromeController.GetVideoNavigation(new Uri(input), 37));
	}

	[Theory]
	[InlineData("", "example.org")]
	[InlineData("Playlist - Album - Site", "Site")]
	[InlineData("123456789012345678901234567", "123456789012345678901234")]
	[InlineData("12345678901234567890123 abc", "12345678901234567890123")]
	public void SitePin_UsesHostOrShortTitle(string title, string expected)
	{
		Assert.Equal(expected, BrowserChromeController.GetSiteLabel("https://example.org/page", title));
	}

	[Fact]
	public void DefaultLayout_ReservesToolbarAndLeavesOptionalButtonsEmpty()
	{
		var layout = BrowserChromeController.CalculateChromeLayout(440, 640, 1, 36, 0, false, 2);
		Assert.Equal(new SKRect(8, 44, 432, 632), layout.Page);
		Assert.Equal(new SKRect(62, 9, 328, 35), layout.Address);
		Assert.True(layout.Pin.IsEmpty);
		Assert.True(layout.Puzzle.IsEmpty);
		Assert.Empty(layout.PinnedIcons);
		Assert.Equal(28, layout.PageRadius);
		Assert.Equal(6, layout.PageTopRadius);
	}

	[Fact]
	public void ScaledLayout_PutsUpToThreePinnedExtensionsImmediatelyLeftOfMenu()
	{
		var layout = BrowserChromeController.CalculateChromeLayout(880, 1280, 2, 36, 140, true, 5);
		Assert.Equal(new SKRect(16, 88, 864, 1264), layout.Page);
		Assert.Equal(140, layout.Pin.Width);
		Assert.Equal(3, layout.PinnedIcons.Length);
		float right = layout.Puzzle.Left;
		foreach (var icon in layout.PinnedIcons)
		{
			Assert.Equal(right - 8, icon.Right);
			Assert.Equal(60, icon.Width);
			right = icon.Left;
		}
		Assert.Equal(right - 8, layout.Address.Right);
	}

	[Fact]
	public void DrawerPlacement_ClampsToNegativeMonitorAndUsesRemainingHeight()
	{
		var monitor = new NativeRect { Left = -1920, Right = 0, Bottom = 900 };
		var anchor = new NativeRect { Left = -120, Right = -20, Top = 300, Bottom = 350 };
		var bounds = BrowserChromeController.GetAnchoredBounds(anchor, monitor, 1.5);
		Assert.Equal((-660, 359, 660, 541), (bounds.Left, bounds.Top, bounds.Width, bounds.Height));
	}

	[Fact]
	public void ExtensionPinLimit_OnlyCountsEnabledPinsAndKeepsSettingsImmutable()
	{
		var settings = new[]
		{
			new BrowserExtension("one", "One", "a", pinned: true),
			new BrowserExtension("two", "Two", "b", pinned: true),
			new BrowserExtension("three", "Three", "c", pinned: true),
			new BrowserExtension("four", "Four", "d")
		};
		Assert.Null(BrowserChromeController.ToggleExtension(settings, settings[3], pin: true));
		var disabled = BrowserChromeController.ToggleExtension(settings, settings[0], pin: false);
		Assert.NotNull(disabled);
		Assert.False(disabled[0].Enabled);
		Assert.True(disabled[0].Pinned);
		Assert.True(settings[0].Enabled);
		var pinned = BrowserChromeController.ToggleExtension(disabled, disabled[3], pin: true);
		Assert.NotNull(pinned);
		Assert.True(pinned[3].Pinned);
		Assert.False(settings[3].Pinned);
		Assert.Same(settings[1], pinned[1]);
	}
}
