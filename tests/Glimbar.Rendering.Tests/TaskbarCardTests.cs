using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarCardTests
{
	[Fact]
	public void OnlyStandardTaskbarLeftClicksUseTheSharedPages()
	{
		var settings = new AppSettings { CustomTaskbar = true, NotificationsPanel = true };
		var targets = new[]
		{
			(TaskbarSlotKind.Quick, QuickPart.Network, TrayCardKind.ControlCenter),
			(TaskbarSlotKind.Quick, QuickPart.Volume, TrayCardKind.Sound),
			(TaskbarSlotKind.Quick, QuickPart.Battery, TrayCardKind.Battery),
			(TaskbarSlotKind.Clock, default, TrayCardKind.Calendar),
			(TaskbarSlotKind.Bell, default, TrayCardKind.Notifications)
		};
		foreach (var (slot, part, expected) in targets)
		{
			TrayCardKind? Page(AppSettings options, TaskbarButton button = TaskbarButton.Left) =>
				TrayCardCoordinator.TaskbarCard(options, button, slot, part);
			Assert.Equal(expected, Page(settings));
			Assert.Null(Page(settings, TaskbarButton.Right));
			Assert.Null(Page(settings with { TaskbarPanelStyle = "windows" }));
			Assert.Null(Page(settings with { MacMenuBar = true }));
			Assert.Null(Page(settings with { CustomTaskbar = false }));
		}
		settings.NotificationsPanel = false;
		Assert.Null(TrayCardCoordinator.TaskbarCard(settings, TaskbarButton.Left, TaskbarSlotKind.Bell, default));
		Assert.Equal(TrayCardKind.Calendar, TrayCardCoordinator.TaskbarCard(settings, TaskbarButton.Left, TaskbarSlotKind.Clock, default));
		Assert.Null(TrayCardCoordinator.TaskbarCard(settings, TaskbarButton.Left, TaskbarSlotKind.Input, default));
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public void QuickOpenerCoversExactlyTheClickablePixelsAfterSwell(bool vertical, bool battery)
	{
		var geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();
		float width = geometry.GetStatusWidth(battery);
		int extent = (int)Math.Round(width * 1.875);
		var bounds = SKRectI.Create(-1280, -256, vertical ? 86 : extent, vertical ? extent : 86);
		for (int i = 0; i < extent; ++i)
		{
			var part = geometry.HitTestPart(i / (extent / width), battery);
			var target = TrayCardCoordinator.QuickAnchor(bounds, part, vertical, battery);
			Assert.True(target.Contains(vertical ? bounds.MidX : bounds.Left + i, vertical ? bounds.Top + i : bounds.MidY));
		}
	}

	[Theory]
	[InlineData(IslandSide.Bottom)]
	[InlineData(IslandSide.Left)]
	[InlineData(IslandSide.Right)]
	public void SideAndBottomPanelsGrowInwardAndReturnToTheSameOpener(IslandSide side)
	{
		var area = new System.Drawing.Rectangle(-1920, -200, 1920, 1080);
		var slot = side switch
		{
			IslandSide.Bottom => new SKRectI(-60, 811, -15, 880),
			IslandSide.Left => new SKRectI(-1920, 814, -1851, 866),
			_ => new SKRectI(-69, 814, 0, 866)
		};
		int edge = side switch { IslandSide.Bottom => slot.Top, IslandSide.Left => slot.Right, _ => slot.Left };
		const int gap = 12;
		double scale = MenuBarCardWindow.ContentScale(area, side, edge, gap, 1.5);
		Assert.Equal(1.5, scale);
		var target = MenuBarCardWindow.Placement(area, slot, default, 528, 840, gap, side)!.Value;
		int center = side == IslandSide.Bottom ? slot.MidX : slot.MidY;
		var spring = new MenuBarCardMotion();
		spring.Open(target.Along / scale, 352, 560, center / scale);
		(double X, double Y) Position() => MenuBarCardWindow.Position(side, edge, spring.Left * scale,
			gap, spring.Width * scale, spring.Height * scale);
		var origin = Position();
		spring.Step(.065f);
		var partial = Position();
		if (side == IslandSide.Bottom) Assert.Equal(edge - gap, partial.Y + spring.Height * scale, 3);
		else if (side == IslandSide.Left) Assert.Equal(edge + gap, partial.X);
		else Assert.Equal(edge - gap, partial.X + spring.Width * scale, 3);
		spring.Step(.5f);
		var full = Position();
		Assert.Equal(side == IslandSide.Left ? slot.Right + gap : side == IslandSide.Right ? slot.Left - gap - 528 : area.Right - gap - 528, full.X, 3);
		Assert.Equal((side == IslandSide.Bottom ? slot.Top : area.Bottom) - gap - 840, full.Y, 3);
		spring.Close();
		spring.Step(.5f);
		Assert.Equal(origin, Position());
	}

	[Fact]
	public void ConstrainedDisplaysFitTheLargestPageWithoutStretchingContent()
	{
		var area = new System.Drawing.Rectangle(-600, -640, 600, 640);
		var bottom = MenuBarCardWindow.ContentScale(area, IslandSide.Bottom, -80, 16, 2);
		var right = MenuBarCardWindow.ContentScale(area, IslandSide.Right, -240, 16, 2);
		Assert.Equal(512, 580 * bottom, 3);
		Assert.Equal(312, 352 * right, 3);
	}
}
