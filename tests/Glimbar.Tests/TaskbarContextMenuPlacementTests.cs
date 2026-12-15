using Glimbar.Core.Clipboard;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class TaskbarContextMenuPlacementTests
{
	[Fact]
	public void TopTaskbarMenuOpensBelowAndKeepsThePointerColumn()
	{
		var screen = new NativeRect { Left = 0, Top = 0, Right = 1600, Bottom = 900 };
		var placement = IslandWindowHost.PlaceTrayMenu(screen, 420, 20, 220, 430, 8, false, (0, 0, 1600, 40));

		Assert.Equal(new PixelRect(420, 48, 220, 430), placement.Rect);
		Assert.Equal(new System.Windows.Point(0, 0), placement.Origin);
	}

	[Fact]
	public void BottomTaskbarMenuOpensAboveWithoutCoveringTheBar()
	{
		var screen = new NativeRect { Left = 0, Top = 0, Right = 1600, Bottom = 900 };
		var placement = IslandWindowHost.PlaceTrayMenu(screen, 420, 880, 220, 430, 8, false, (0, 860, 1600, 900));

		Assert.Equal(new PixelRect(420, 422, 220, 430), placement.Rect);
		Assert.Equal(852, placement.Rect.Bottom);
		Assert.Equal(new System.Windows.Point(0, 1), placement.Origin);
	}

	[Fact]
	public void RightToLeftMenuUsesTheClickAsItsRightEdge()
	{
		var screen = new NativeRect { Left = 0, Top = 0, Right = 1600, Bottom = 900 };
		var placement = IslandWindowHost.PlaceTrayMenu(screen, 1550, 880, 220, 430, 8, true, (0, 860, 1600, 900));

		Assert.Equal(1330, placement.Rect.Left);
		Assert.Equal(1550, placement.Rect.Right);
	}

	[Theory]
	[InlineData(true, -1864)]
	[InlineData(false, -256)]
	public void VerticalTaskbarMenuChoosesTheSideWithRoom(bool onLeft, int expectedLeft)
	{
		var screen = new NativeRect { Left = -1920, Top = -120, Right = 0, Bottom = 960 };
		var bar = onLeft ? (-1920, -120, -1872, 960) : (-48, -120, 0, 960);
		var placement = IslandWindowHost.PlaceTrayMenu(screen, onLeft ? -1896 : -24, 500, 200, 300, 8, false, bar);

		Assert.Equal(expectedLeft, placement.Rect.Left);
		Assert.Equal(500, placement.Rect.Top);
	}

	[Fact]
	public void PowerSubmenuOpensBesideItsParentRowAndFlipsAtTheScreenEdge()
	{
		var screen = new NativeRect { Left = -1920, Top = -120, Right = 0, Bottom = 960 };
		var right = IslandWindowHost.PlaceSubmenu(screen, (-1200, 200, -1000, 240), 240, 300, 6);
		Assert.Equal(new PixelRect(-994, 200, 240, 300), right.Rect);
		Assert.Equal(new System.Windows.Point(0, 0), right.Origin);

		var left = IslandWindowHost.PlaceSubmenu(screen, (-300, 800, -100, 840), 240, 300, 6);
		Assert.Equal(new PixelRect(-546, 660, 240, 300), left.Rect);
		Assert.Equal(new System.Windows.Point(1, 0), left.Origin);
	}

	[Fact]
	public void MenuViewportAccountsForMonitorDpiAndApplicationScale()
	{
		var screen = new NativeRect { Left = -2560, Top = 0, Right = 0, Bottom = 1440 };
		var size = IslandWindowHost.GetPopupMaxContentSize(screen, 1.5, 1.25);

		Assert.Equal(2496 / 1.875, size.Width, 5);
		Assert.Equal(1376 / 1.875, size.Height, 5);
	}
}
