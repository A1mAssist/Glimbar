using System.Collections.Concurrent;
using Glimbar.App;
using Glimbar.Core.Widgets;

namespace Glimbar.Tests;

public sealed class DesktopWidgetPlacementTests
{
	[Theory]
	[InlineData(true, 10, 20)]
	[InlineData(false, 100, 200)]
	public void MovingAWidgetPreservesItsSettingsAndHonorsLock(bool locked, double x, double y)
	{
		var settings = new AppSettings { LockDesktopWidgets = locked, DesktopWidgets = [new("Text", 10, 20, 115, "Personal")] };
		var updated = IslandController.PlaceWidgetOnMonitor(settings, "Text", 100, 200, _ => true);
		Assert.Equal(new DesktopWidget("Text", x, y, 115, "Personal"), Assert.Single(updated.DesktopWidgets));
		Assert.Equal(10, settings.DesktopWidgets[0].X);
	}

	[Fact]
	public void CopiesOnSeparateDisplaysReceiveUniqueKeysAndRefreshTogether()
	{
		var settings = new AppSettings
		{
			LockDesktopWidgets = true,
			TextWidgetText = "  Hello\r\n  world ",
			DesktopWidgets = [new("Text", 1, 2), new("Text@2", 3, 4), new("Todo", 5, 6)]
		};
		var updated = IslandController.PlaceWidgetOnMonitor(settings, "Text", 7, 8, _ => false);
		Assert.Equal(new DesktopWidget("Text@3", 7, 8, null, "Hello world"), updated.DesktopWidgets[^1]);
		var queue = new ConcurrentQueue<string>();
		IslandController.QueueWidgetRefresh(updated.DesktopWidgets, WidgetTiles.Text, queue);
		Assert.Equal(["Text", "Text@2", "Text@3"], queue.ToArray());
	}
}
