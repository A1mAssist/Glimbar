using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class MenuBarWorkAreaTests
{
	[Theory]
	[InlineData(IslandSide.Top, 1, -1920, -1080, 0, -1026)]
	[InlineData(IslandSide.Bottom, 3, -1920, -54, 0, 0)]
	[InlineData(IslandSide.Left, 0, -1920, -1080, -1866, 0)]
	[InlineData(IslandSide.Right, 2, -54, -1080, 0, 0)]
	public void EachEdgeClaimsOnlyItsOwnStrip(IslandSide side, int edge, int left, int top, int right, int bottom)
	{
		using var bar = new TaskbarAppBar(0);
		var data = bar.BuildPositionData(new NativeRect { Left = -1920, Top = -1080 }, 54, side);
		Assert.Equal((uint)edge, data.Edge);
		Assert.Equal((left, top, right, bottom), (data.Bounds.Left, data.Bounds.Top, data.Bounds.Right, data.Bounds.Bottom));
	}

	[Fact]
	public void ShellAdjustedOriginPreservesMenuHeightAndLeavesBottomDockAlone()
	{
		var room = new NativeRect { Left = 20, Top = 40, Right = 1920, Bottom = 1000 };
		var menu = TaskbarAppBar.GetAppBarBounds(room, 51, IslandSide.Top);
		var dock = TaskbarAppBar.GetAppBarBounds(room, 81, IslandSide.Bottom);
		Assert.Equal((20, 40, 1920, 91), (menu.Left, menu.Top, menu.Right, menu.Bottom));
		Assert.Equal((919, 1000), (dock.Top, dock.Bottom));
	}
}
