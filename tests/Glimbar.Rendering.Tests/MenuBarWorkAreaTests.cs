using System.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class MenuBarWorkAreaTests
{
	[Fact]
	public void RetryIsThrottledAndClosingPreventsLateReservations()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				int layouts = 0;
				using var area = new MenuBarWorkArea(new Window(), () => layouts++);
				area.Refresh(1999);
				Assert.Equal(0, layouts);
				area.Refresh(2000);
				area.Refresh(2001);
				area.Refresh(3999);
				Assert.Equal(1, layouts);
				area.Refresh(4000);
				Assert.Equal(2, layouts);
				area.Dispose();
				area.Refresh(6000);
				Assert.Equal(2, layouts);
				Assert.True(area.Reserve(SKRectI.Create(1920, 1080), 54).IsEmpty);
			}
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
		if (failure != null) throw failure;
	}

	[Theory]
	[InlineData(0, 36, 0, true)]
	[InlineData(0, 54, 53, true)]
	[InlineData(0, 54, 54, false)]
	[InlineData(0, 54, 80, false)]
	[InlineData(-1080, 54, -1080, true)]
	[InlineData(-1080, 54, -1026, false)]
	public void ReclaimsAResetWorkAreaWithoutAddingAnotherStrip(int top, int height, int workTop, bool recover)
	{
		var strip = SKRectI.Create(-1920, top, 1920, height);
		var work = new SKRectI(-1920, workTop, 0, top + 1000);
		Assert.Equal(recover, MenuBarWorkArea.NeedsRecovery(strip, work));
	}

	[Fact]
	public void MissingGeometryAndAnotherMonitorsWorkAreaCannotTriggerRecovery()
	{
		var strip = SKRectI.Create(1920, 0, 1920, 54);
		Assert.False(MenuBarWorkArea.NeedsRecovery(default, strip));
		Assert.False(MenuBarWorkArea.NeedsRecovery(strip, default));
		Assert.False(MenuBarWorkArea.NeedsRecovery(strip, SKRectI.Create(0, 0, 1920, 1080)));
	}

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
