using Glimbar.App;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Panel;
using Glimbar.Core.Widgets;
using Glimbar.Rendering;
using Glimbar.Scene;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class PanelFrameTests
{
	[Theory]
	[InlineData(CardPanel.Controls, false)]
	[InlineData(CardPanel.Clipboard, true)]
	[InlineData(CardPanel.Notifications, true)]
	[InlineData(CardPanel.Widgets, true)]
	public void OtherScreensOnlyRefreshTimeSensitivePanelsOnClockTicks(CardPanel page, bool redraw)
	{
		var panel = new CardPanelController(new IslandMetrics());
		panel.SelectPanel(page);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		Assert.Equal(IslandMode.Expanded, panel.Mode);
		Assert.Equal(page, panel.CurrentPanel);
		Assert.Equal(redraw, FrameLoopCoordinator.NeedsClockRedraw(panel));
	}

	[Fact]
	public void OnlyClockWidgetsLeaveTheSharedSnapshotUnbuilt()
	{
		int builds = 0;
		var frame = new PanelFrame((now, islandOnly) =>
		{
			builds++;
			return PanelContent.Empty with { TimerNow = now, CalendarStatus = islandOnly ? "compact" : "full" };
		});

		frame.Begin(1);
		Assert.Equal(1, frame.ForDesktop(WidgetTiles.MusicCover).TimerNow);
		Assert.Equal(1, frame.ForDesktop(WidgetTiles.MusicRecord).TimerNow);
		Assert.Equal(1, frame.ForDesktop(WidgetTiles.Progress).TimerNow);
		Assert.Equal(0, builds);
		frame.EnsureContent();
		Assert.Equal("compact", frame.Get().CalendarStatus);
		frame.EnsureContent();
		Assert.Equal(1, builds);

		frame.Begin(2);
		Assert.Equal("full", frame.ForDesktop(WidgetTiles.Weather).CalendarStatus);
		Assert.Equal(2, frame.ForDesktop(WidgetTiles.Timer).TimerNow);
		frame.EnsureContent();
		Assert.Equal("full", frame.Get().CalendarStatus);
		Assert.Equal(2, builds);

		frame.Begin(3);
		Assert.Equal("compact", frame.Get().CalendarStatus);
		Assert.Equal("full", frame.ForDesktop(WidgetTiles.Weather).CalendarStatus);
		Assert.Equal(3, frame.Get().TimerNow);
		Assert.Equal(4, builds);
	}

	[Fact]
	public void ExpandedPanelDataSurvivesUntilTheLastFadeFrame()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		Assert.False(PanelSnapshotCoordinator.NeedsPanel(controller));
		controller.SetOpenRequested(true);
		Assert.True(PanelSnapshotCoordinator.NeedsPanel(controller));
		controller.SnapToTargets();
		controller.SetOpenRequested(false);
		Assert.True(controller.IsFadingOutPanel);
		Assert.True(PanelSnapshotCoordinator.NeedsPanel(controller));
		controller.SnapToTargets();
		Assert.False(PanelSnapshotCoordinator.NeedsPanel(controller));
	}
}
