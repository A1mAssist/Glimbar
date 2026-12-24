using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskViewInteractionTests
{
	[Theory]
	[InlineData(91)]
	[InlineData(92)]
	public void OnlyAnAcceptedWinTabConsumesTheChordAndItsRepeat(int win)
	{
		int calls = 0, suppressions = 0;
		bool enabled = false;
		var keys = new HashSet<int> { win };
		var handler = new TaskbarNumberKeyHook.ShortcutHandler(_ => false, null, keys.Contains,
			() => suppressions++, null, () => { calls++; return enabled; });
		Assert.False(handler.HandleKey(9, true, false));
		Assert.False(handler.HandleKey(9, false, true));
		enabled = true;
		foreach (int modifier in new[] { 16, 17, 18 })
		{
			keys.Add(modifier);
			Assert.False(handler.HandleKey(9, true, false));
			keys.Remove(modifier);
		}
		Assert.True(handler.HandleKey(9, true, false));
		Assert.True(handler.HandleKey(9, true, false));
		keys.Clear();
		Assert.True(handler.HandleKey(9, false, true));
		Assert.False(handler.HandleKey(9, true, false));
		Assert.Equal(2, calls);
		Assert.Equal(1, suppressions);
	}

	[Fact]
	public void MixedDriverChordDoesNotBecomeAStartTapOrBreakTheNextTap()
	{
		var detector = new WindowsKeyTapDetector();
		detector.ProcessKeyEvent(91, true, false, 1);
		detector.CancelTap();
		detector.ProcessKeyEvent(91, true, false, 40);
		Assert.Equal(0u, detector.ProcessKeyEvent(91, false, true, 50));
		detector.ProcessKeyEvent(91, true, false, 70);
		Assert.Equal(91u, detector.ProcessKeyEvent(91, false, true, 100));
	}

	[Fact]
	public void WindowsAssignmentsSeparateTapsFromSwipesAndThreeFromFour()
	{
		Assert.Equal("ThreeFingerSlideEnabled", PrecisionTouchpadSource.GestureSetting(3, false));
		Assert.Equal("ThreeFingerTapEnabled", PrecisionTouchpadSource.GestureSetting(3, true));
		Assert.Equal("FourFingerSlideEnabled", PrecisionTouchpadSource.GestureSetting(4, false));
		Assert.Equal("FourFingerTapEnabled", PrecisionTouchpadSource.GestureSetting(4, true));
	}

	[Theory]
	[InlineData(5, 5.0, 1.0, 1)]
	[InlineData(5, 29.0, 1.0, 1)]
	[InlineData(5, 30.0, 1.0, 2)]
	[InlineData(5, 50.0, 1.0, 3)]
	[InlineData(5, 200.0, 1.0, 4)]
	[InlineData(5, 30.0, -1.0, -2)]
	[InlineData(1, 50.0, 1.0, 0)]
	public void HorizontalSwipeTravelSelectsPagedRingCards(int count, double distance, double direction, int expected)
	{
		Assert.Equal(expected, AltTabRingController.SwipeTargetIndex(count, distance, (float)direction));
	}

	[Fact]
	public void HorizontalSwipeFollowsTravelContinuouslyAndNeverLoopsPastTheLastCard()
	{
		Assert.Equal(1.5, AltTabRingController.SwipeVisualIndex(30, 1f), 3);
		Assert.Equal(-1.5, AltTabRingController.SwipeVisualIndex(30, -1f), 3);
		Assert.Equal(0, AltTabRingController.SwipeVisualIndex(-4, 1f));
		Assert.Equal(4, AltTabRingController.SwipeTargetIndex(5, 200, 1f));
		Assert.Equal(-4, AltTabRingController.SwipeTargetIndex(5, 200, -1f));
	}

	[Fact]
	public void FullScreenShellHostsCannotBeParkedAsVolumeFlyoutsEvenInTheRightBand()
	{
		const int style = 0x08000008;
		var pill = new NativeRect { Right = 320, Bottom = 75 };
		Assert.True(VolumeFlyoutHider.MatchesFlyout(style, 18, pill));
		Assert.True(VolumeFlyoutHider.MatchesFlyout(style, null, pill));
		Assert.False(VolumeFlyoutHider.MatchesFlyout(style, 17, pill));
		Assert.False(VolumeFlyoutHider.MatchesFlyout(8, 18, pill));
		Assert.False(VolumeFlyoutHider.MatchesFlyout(style, 18, new NativeRect { Left = -1920, Bottom = 1080 }));
		Assert.False(VolumeFlyoutHider.MatchesFlyout(style, null, new NativeRect { Right = 768, Bottom = 1024 }));
	}

	[Theory]
	[InlineData(1920, 1080)]
	[InlineData(640, 1050)]
	[InlineData(1024, 576)]
	[InlineData(3440, 1440)]
	public void EachDisplayFitsEveryPageWithCaptionsAndPreservesAspectRatio(int width, int height)
	{
		var display = new Size(width, height);
		Assert.Empty(TaskViewLayout.Arrange(display, []));
		for (int count = 1; count <= TaskViewLayout.Capacity(display); count++)
		{
			var frames = Enumerable.Range(0, count).Select(i => new Rect(-1900, -340, i % 3 == 0 ? 480 : 1600, 900)).ToArray();
			var layout = TaskViewLayout.Arrange(display, frames);
			for (int i = 0; i < count; i++)
			{
				Rect rect = layout[i];
				Assert.Equal(frames[i].Width / frames[i].Height, rect.Width / rect.Height, 8);
				Assert.InRange(rect.Left, 4, width - rect.Width - 4);
				Assert.True(rect.Top >= TaskViewLayout.Header - 0.01);
				Assert.True(rect.Bottom + TaskViewLayout.Caption < height - 48);
				for (int j = 0; j < i; j++)
				{
					Rect outer = layout[j];
					outer.Inflate(8, 8);
					outer.Height += TaskViewLayout.Caption;
					Assert.False(rect.IntersectsWith(outer));
				}
			}
		}
	}

	[Fact]
	public void ReversingDuringSettleStartsAtTheVisibleFrame()
	{
		Assert.Equal(0.6, TaskViewSession.DragProgress(0.6, true, 0));
		Assert.Equal(0.3, TaskViewSession.DragProgress(0.6, true, 0.5));
		Assert.Equal(0.8, TaskViewSession.DragProgress(0.6, false, 0.5));
		var start = new Rect(-100, 0, 1200, 600);
		var end = new Rect(100, 100, 400, 200);
		var bounds = TaskViewLayout.ToPixels(TaskViewLayout.Tween(start, end, 0.5), 1.25);
		Assert.Equal((0, 62, 1000, 562), (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
	}

	[Fact]
	public void CancellingAnOpenOrCloseRestoresItsStartingState() => OnSta(() =>
	{
		var settings = new AppSettings { ReduceMotion = true };
		int ended = 0;
		using var session = new TaskViewSession(null!, settings, () => ended++);
		session.Follow(new(4, TouchpadDirection.Up, TouchpadPhase.Commit, 1), closing: false);
		Assert.True(session.WantsOpen);
		session.Follow(new(4, TouchpadDirection.Down, TouchpadPhase.Cancel, 0), closing: true);
		Assert.True(session.WantsOpen);
		Assert.Equal(0, ended);
		session.Follow(new(4, TouchpadDirection.Down, TouchpadPhase.Commit, 1), closing: true);
		Assert.False(session.WantsOpen);
		session.Dispose();
		Assert.Equal(1, ended);
		using var cancelled = new TaskViewSession(null!, settings, () => ended++);
		cancelled.Follow(new(3, TouchpadDirection.Up, TouchpadPhase.Cancel, 0), closing: false);
		Assert.Equal(2, ended);
	});

	[Fact]
	public void OverviewPaginatesPerMonitorAndOnlyAcceptsDropsOnOtherDesktops() => OnSta(() =>
	{
		var icons = new WindowIconService();
		var settings = new AppSettings { ReduceMotion = true };
		var theme = new ThemeService(icons);
		theme.ApplyThemeSettings(settings);
		var controls = new WindowControlFactory(theme, icons);
		using var session = new TaskViewSession(controls, settings, () => { });
		var window = new TaskViewWindow(controls, session, true);
		try
		{
			var display = new Size(960, 640);
			int capacity = TaskViewLayout.Capacity(display);
			var sources = Enumerable.Range(0, capacity + 1).Select(i => new TaskViewSource(0, 0, $"Window {i}",
				new Rect(-1100, 90, 800, 600), false, false)).ToArray();
			OverviewDesktop[] desktops = [new(Guid.NewGuid(), "One", true), new(Guid.NewGuid(), "Two", false)];
			window.Populate(new NativeRect { Left = -1200, Bottom = 800 }, 1.25, desktops, sources);
			var root = (Grid)window.Content;
			window.Content = null;
			window.Draw(1, null);
			root.Measure(display);
			root.Arrange(new Rect(display));
			root.UpdateLayout();
			var canvas = Assert.Single(root.Children.OfType<Canvas>());
			Assert.Equal(capacity, canvas.Children.Count);
			Assert.All(canvas.Children.OfType<TaskViewTile>(), tile => Assert.Equal(80, tile.Source.Frame.X));
			var header = Assert.Single(root.Children.OfType<TaskViewDesktopBar>());
			var scroll = Assert.Single(Assert.Single(header.Children.OfType<DockPanel>()).Children.OfType<ScrollViewer>());
			var strip = (StackPanel)scroll.Content;
			Point Center(int i)
			{
				var chip = (Border)strip.Children[i];
				return chip.TranslatePoint(new Point(chip.ActualWidth / 2, chip.ActualHeight / 2), header);
			}
			Assert.Null(header.DropTarget(Center(0)));
			Assert.Equal(desktops[1].Id, header.DropTarget(Center(1)));
			Assert.Null(header.DropTarget(new Point(-1, 0)));
			window.Step(-1);
			Assert.Equal($"Window {capacity}", Assert.Single(canvas.Children.OfType<TaskViewTile>()).Source.Title);
			window.Step(1);
			Assert.Equal(capacity, canvas.Children.Count);
			window.SetDesktops([]);
			Assert.False(header.CanMove);
			window.Prune();
			Assert.Empty(canvas.Children);
		}
		finally { window.Close(); }
	});

	private static void OnSta(Action verify)
	{
		Exception? failure = null;
		var thread = new Thread(() => failure = Record.Exception(verify)) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);
	}
}
