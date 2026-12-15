using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandWindowHostTests
{
	[Fact]
	public void WidgetPositionCallbackReceivesTheRequestedMonitorCoordinates()
	{
		var previous = IslandWindowHost.WidgetPositionChanged;
		var changes = new List<(string Tile, (double X, double Y)? Position)>();
		try
		{
			IslandWindowHost.WidgetPositionChanged = (tile, position) => changes.Add((tile, position));
			IslandWindowHost.WidgetPositionChanged("Clock@2", (-240, 72));
			IslandWindowHost.WidgetPositionChanged("Clock@2", null);
			Assert.Equal((-240d, 72d), changes[0].Position);
			Assert.Null(changes[1].Position);
		}
		finally
		{
			IslandWindowHost.WidgetPositionChanged = previous;
		}
	}

	[Theory]
	[InlineData(true, "on")]
	[InlineData(false, "off")]
	[InlineData(null, "auto")]
	public void AccessibilityOptionsRoundTrip(bool? value, string key)
	{
		Assert.Equal(key, IslandWindowHost.FormatAccessibilityOption(value));
		Assert.Equal(value, IslandWindowHost.ParseAccessibilityOption(key));
	}

	[Fact]
	public void UnrecognizedAccessibilityOptionsFollowWindows() =>
		Assert.Null(IslandWindowHost.ParseAccessibilityOption("unknown"));

	[Theory]
	[InlineData(-1920, -120, true)]
	[InlineData(-1811, -21, true)]
	[InlineData(-1921, -120, false)]
	[InlineData(-1920, -121, false)]
	[InlineData(-1810, -21, false)]
	[InlineData(-1811, -20, false)]
	public void PopupHitTestIncludesOnlyTheLeftAndTopEdges(int x, int y, bool inside) =>
		Assert.Equal(inside, IslandWindowHost.IsOverPopupOpener((-1920, -120, -1810, -20), x, y));

	[Fact]
	public void TrayMenuKeepsClearOfTheBarAndOpensTowardsAvailableSpace()
	{
		var screen = new NativeRect { Left = -1200, Top = -200, Right = 0, Bottom = 600 };
		var rtl = IslandWindowHost.PlaceTrayMenu(screen, -300, 200, 150, 250, 8, true);
		Assert.Equal(new PixelRect(-450, 200, 150, 250), rtl.Rect);
		Assert.Equal(new System.Windows.Point(1, 0), rtl.Origin);

		var side = IslandWindowHost.PlaceTrayMenu(screen, -1190, 500, 150, 250, 8, true, (-1200, -200, -1160, 600));
		Assert.Equal(new PixelRect(-1152, 250, 150, 250), side.Rect);
		Assert.Equal(new System.Windows.Point(0, 1), side.Origin);

		var bottom = IslandWindowHost.PlaceTrayMenu(screen, -10, 590, 150, 250, 8, false, (-1200, 560, 0, 600));
		Assert.Equal(new PixelRect(-160, 302, 150, 250), bottom.Rect);
		Assert.Equal(new System.Windows.Point(1, 1), bottom.Origin);

		var start = IslandWindowHost.PlaceTrayMenu(
			new NativeRect { Left = 0, Top = 0, Right = 1600, Bottom = 900 },
			420, 750, 220, 430, 8, false, (0, 760, 1600, 800));
		Assert.Equal(420, start.Rect.Left);
		Assert.True(start.Rect.Bottom <= 752);
	}

	[Theory]
	[InlineData(false, -250, -1864, -112)]
	[InlineData(true, 100, -456, 100)]
	[InlineData(true, 850, -456, 352)]
	public void SideMenuStaysNextToTheBarAndWithinVerticalMargins(bool right, int buttonTop, int left, int top)
	{
		var anchor = new StartAnchor(0, 0, 0, -1920, 0, -120)
		{
			Edge = right ? IslandSide.Right : IslandSide.Left,
			BarLeft = right ? -48 : -1920,
			BarRight = right ? 0 : -1872,
			ButtonTop = buttonTop,
			ScreenBottom = 960
		};

		Assert.Equal(new PixelRect(left, top, 400, 600), IslandWindowHost.ComputeStartMenuBounds(anchor, 400, 600, 8));
	}

	[Fact]
	public void HorizontalMenuCentersOnTheMonitorAndKeepsItsSizeWhenSpaceRunsOut()
	{
		var anchor = new StartAnchor(-1910, -1890, 920, -1920, 0, -120) { Edge = IslandSide.Bottom };
		Assert.Equal(new PixelRect(-1160, 312, 400, 600), IslandWindowHost.ComputeStartMenuBounds(anchor, 400, 600, 8));
		Assert.Equal(new PixelRect(-1912, -112, 2000, 1200), IslandWindowHost.ComputeStartMenuBounds(anchor, 2000, 1200, 8));
	}

	[Theory]
	[InlineData(-1, -1, 500, 500, -320, 150, -200, 230)]
	[InlineData(1, 1, -500, -500, -600, -70, -480, 10)]
	[InlineData(0, -1, 50, -40, -600, -110, -200, 230)]
	[InlineData(1, 0, 80, 90, -600, -70, -120, 230)]
	public void ResizeKeepsTheOppositeEdgesFixedAndEnforcesMinimumDimensions(int edgeX, int edgeY, int dx, int dy,
		int left, int top, int right, int bottom)
	{
		var bounds = new NativeRect { Left = -600, Top = -70, Right = -200, Bottom = 230 };
		var result = IslandWindowHost.ResizeFromEdge(bounds, edgeX, edgeY, dx, dy, 120, 80);
		Assert.Equal((left, top, right, bottom), (result.Left, result.Top, result.Right, result.Bottom));
	}

	[Theory]
	[InlineData("world")]
	[InlineData("analog")]
	[InlineData("date")]
	public void WidgetToggleRemovesAllMatchingInstancesWithoutChangingOtherTiles(string style)
	{
		var clock = new DesktopWidget("Clock@2", -120, 75, 140);
		var timer = new DesktopWidget("Timer", 24, 24);
		DesktopWidget[] widgets = [new("Clock", 1, 2), clock, new("Clock@3", 4, 5), timer];

		var remaining = IslandWindowHost.ToggleWidget(widgets, WidgetTiles.Clock, style);
		Assert.Same(timer, Assert.Single(remaining));
		var added = IslandWindowHost.ToggleWidget(remaining, WidgetTiles.Clock, style);
		Assert.Collection(added, item => Assert.Same(timer, item), item => Assert.Equal("Clock", item.Tile));
		Assert.Same(timer, Assert.Single(IslandWindowHost.ToggleWidget(added, WidgetTiles.Clock, style)));
		Assert.Equal(4, widgets.Length);
		Assert.Same(clock, widgets[1]);
	}

	[Theory]
	[InlineData("10% of 30", "10% * 30")]
	[InlineData("10%OF(30)", "10% *(30)")]
	[InlineData("10% office", "10% office")]
	public void CalculatorRewritesOnlyThePercentOfOperator(string expression, string expected) =>
		Assert.Equal(expected, IslandWindowHost.NormalizeCalculatorPercent(expression));

	[Theory]
	[InlineData(" abC019 ", "#ABC019")]
	[InlineData(" #0f133a", "#0F133A")]
	public void ChatColorBindingNormalizesPrefixAndCase(string value, string expected) =>
		Assert.Equal(expected, IslandWindowHost.NormalizeHexColor(value));
}
