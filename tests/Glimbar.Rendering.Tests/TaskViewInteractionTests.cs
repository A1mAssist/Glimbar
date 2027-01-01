using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Input;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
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
	public void WindowSwipesWakeOnceAndKeepTheLastPositionBeforeEachCommit()
	{
		var buffer = new AltTabRingCoordinator.SwipeBuffer();
		buffer.Clear(1);
		var move = new TouchpadGesture(3, TouchpadDirection.Left, TouchpadPhase.Update, 1) { Distance = 50 };
		var back = move with { Distance = 31 };
		var lift = new TouchpadGesture(3, TouchpadDirection.Left, TouchpadPhase.Commit, 1);
		Assert.True(buffer.Enqueue(move, 1));
		for (int i = 0; i < 80; i++) Assert.False(buffer.Enqueue(move with { Distance = i + 1 }, 1));
		Assert.False(buffer.Enqueue(back, 1));
		Assert.False(buffer.Enqueue(lift, 1));
		Assert.False(buffer.Enqueue(move, 1));
		Assert.False(buffer.Enqueue(lift, 1));
		foreach (var expected in new[] { back, lift, move, lift })
		{
			Assert.True(buffer.TryTake(out var actual));
			Assert.Equal(expected, actual);
		}
		Assert.False(buffer.Pending);
		Assert.True(buffer.Enqueue(move, 1));
	}

	[Fact]
	public void CancellingDropsUnseenMotionAndRestartRejectsOldInput()
	{
		var buffer = new AltTabRingCoordinator.SwipeBuffer();
		var move = new TouchpadGesture(4, TouchpadDirection.Right, TouchpadPhase.Update, 0.5) { Distance = 10 };
		var cancel = move with { Phase = TouchpadPhase.Cancel };
		buffer.Enqueue(move, 0);
		buffer.Enqueue(cancel, 0);
		Assert.True(buffer.TryTake(out var actual));
		Assert.Equal(cancel, actual);
		Assert.False(buffer.TryTake(out _));
		buffer.Enqueue(move, 0);
		buffer.Clear(1);
		Assert.False(buffer.Enqueue(move with { Phase = TouchpadPhase.Commit }, 0));
		Assert.False(buffer.Pending);
		Assert.True(buffer.Enqueue(move, 1));
		buffer.Clear();
		Assert.False(buffer.TryTake(out _));
		Assert.True(buffer.Enqueue(move, 1));
	}

	[Fact]
	public void ABackgroundXamlHostIsNotAnOpenWindowsSwitcher()
	{
		const string host = "XamlExplorerHostIslandWindow";
		var screen = new NativeRect { Left = -1920, Bottom = 1080 };
		var flyout = new NativeRect { Left = -1100, Right = -820, Bottom = 80 };
		Assert.False(TaskSwitcherDetector.IsSwitcherSurface(host, false, screen, screen));
		Assert.False(TaskSwitcherDetector.IsSwitcherSurface(host, true, flyout, screen));
		Assert.True(TaskSwitcherDetector.IsSwitcherSurface(host, true, screen, screen));
		Assert.True(TaskSwitcherDetector.IsSwitcherSurface("MultitaskingViewFrame", false, screen, screen));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AltTabFollowsTheForegroundInsteadOfTheIslandOverABackgroundGame(bool islandHidden)
	{
		var utility = new AltTabScreen(Game: false, islandHidden, Active: true);
		var game = new AltTabScreen(Game: true, islandHidden, Active: false);
		Assert.True(ScreenVisibilityRule.NeedsHideOnOtherScreens(false, [game]));
		Assert.True(ScreenVisibilityRule.NeedsHideOnOtherScreens(false, [utility, game]));
		Assert.False(ScreenVisibilityRule.NeedsHideOnOtherScreens(false, [utility, game with { Active = true }]));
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
	public void LiftBetweenFramesSettlesFromTheLastTouchRatherThanReplayingTheSwipe() => OnSta(() =>
	{
		int ended = 0;
		using var session = new TaskViewSession(null!, new AppSettings { ReduceMotion = false }, () => ended++);
		void Swipe(bool closing, double progress)
		{
			var direction = closing ? TouchpadDirection.Down : TouchpadDirection.Up;
			session.Follow(new(4, direction, TouchpadPhase.Update, progress), closing);
			session.Follow(new(4, direction, TouchpadPhase.Commit, 1), closing);
		}
		Swipe(false, 1);
		Assert.True(session.WantsOpen);
		Swipe(true, 0.6);
		Assert.Equal(0, ended);
		Swipe(false, 1);
		Swipe(true, 1);
		Assert.Equal(1, ended);
	});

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
	public void OnlyReachableOverviewActionsRequestPreparation()
	{
		var off = new AppSettings { TaskViewEnabled = false, TouchpadGestures = false };
		Assert.False(TaskViewCoordinator.UsesOverview(off));
		Assert.True(TaskViewCoordinator.UsesOverview(off with { TaskViewEnabled = true }));
		var touch = off with { TouchpadGestures = true };
		Assert.True(TaskViewCoordinator.UsesOverview(touch));
		var remapped = touch.WithGestureAction(3, TouchpadDirection.Up, TouchpadAction.Launchpad)
			.WithGestureAction(4, TouchpadDirection.Up, TouchpadAction.None);
		Assert.False(TaskViewCoordinator.UsesOverview(remapped));
		Assert.True(TaskViewCoordinator.UsesOverview(remapped.WithGestureAction(4, TouchpadDirection.Tap, TouchpadAction.Overview)));
	}

	[Theory]
	[InlineData(SKColorType.Bgra8888, SKAlphaType.Premul, false)]
	[InlineData(SKColorType.Rgba8888, SKAlphaType.Unpremul, false)]
	[InlineData(SKColorType.Bgra8888, SKAlphaType.Premul, true)]
	public void IconCopyKeepsTheFullSizeAndPixelsAfterTheWorkerReleasesItsImage(SKColorType color, SKAlphaType alpha, bool encoded) => OnSta(() =>
	{
		var copy = Task.Run(() =>
		{
			using var pixels = new SKBitmap(new SKImageInfo(40, 40, color, alpha));
			pixels.Erase(new SKColor(20, 40, 60, 128));
			using var raster = SKImage.FromBitmap(pixels);
			using var png = raster.Encode(SKEncodedImageFormat.Png, 100);
			using var image = encoded ? SKImage.FromEncodedData(png) : SKImage.FromBitmap(pixels);
			return TaskViewTile.CopyIcon(image);
		}).GetAwaiter().GetResult();
		Assert.NotNull(copy);
		Assert.True(copy.IsFrozen);
		Assert.Equal((40, 40), (copy.PixelWidth, copy.PixelHeight));
		byte[] pixel = new byte[4];
		copy.CopyPixels(new Int32Rect(39, 39, 1, 1), pixel, 4, 0);
		Assert.Equal(new byte[] { 30, 20, 10, 128 }, pixel);
	});

	[Fact]
	public void PreparedCaptionKeepsTheRevealThresholdEvenWhenFrameDoesNotMove() => OnSta(() =>
	{
		var controls = TaskViewWindow.CreateControls(warm: true);
		var frame = new Rect(30, 20, 310, 180);
		var source = new TaskViewSource(0, 0, "Document", frame, false, false);
		using var tile = new TaskViewTile(controls, source, frame, false, new ControlTemplate(typeof(Button)),
			controls.CreateStartMenuButtonTemplate(), () => { }, _ => { });
		var caption = Assert.Single(tile.Children.OfType<Grid>());
		Assert.Empty(caption.Children);
		tile.Highlight(true);
		tile.PrepareCaption();
		tile.Draw(0, 1, 0.90, 0.01);
		Assert.Equal(Visibility.Hidden, caption.Visibility);
		tile.Draw(0, 1, 0.91, 0.01);
		Assert.Equal(Visibility.Visible, caption.Visibility);
		Assert.True(double.IsNaN(caption.Width));
		var close = Assert.Single(caption.Children.OfType<Button>());
		Assert.Equal(Visibility.Visible, close.Visibility);
		tile.Highlight(false);
		Assert.Equal(Visibility.Hidden, close.Visibility);
		tile.Draw(0, 1, 0.75, 0.01);
		Assert.NotEqual(Visibility.Visible, caption.Visibility);
		tile.Draw(0, 1, 1, 0.01, new Point(250, 200));
		Assert.NotEqual(Visibility.Visible, caption.Visibility);
		tile.Draw(0, 1, 1, 0.01);
		Assert.Equal(Visibility.Visible, caption.Visibility);
		Assert.Same(close, Assert.Single(caption.Children.OfType<Button>()));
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

	[Theory]
	[InlineData(1280, 800, true)]
	[InlineData(640, 720, false)]
	public void SingleDesktopStillOffersLayoutsAndCrossDisplayDropsWithoutRebuildingOtherTiles(int width, int height, bool saved) => OnSta(() =>
	{
		var settings = new AppSettings { ReduceMotion = true, WindowWorkspace = saved ? [new(10, 20, 30, "Display", 96, 20, 30, 800, 600, false, false)] : [] };
		var controls = TaskViewWindow.CreateControls(warm: false);
		controls.Theme.ApplyThemeSettings(settings);
		using var session = new TaskViewSession(controls, settings, () => { });
		var window = new TaskViewWindow(controls, session, true);
		try
		{
			var display = new Size(width, height);
			var bounds = new NativeRect { Left = -width, Bottom = height };
			TaskViewSource source = new(0, 0, "Report", new Rect(-width + 30, 20, 800, 480), false, false);
			var other = source with { Title = "Notes" };
			OverviewDesktop[] desktops = [new(Guid.NewGuid(), "Desktop 1", true)];
			var root = (Grid)window.Content;
			window.Content = null;
			window.Populate(bounds, 1, desktops, [source, other]);
			window.Draw(1, null);
			root.Measure(display);
			root.Arrange(new Rect(display));
			root.UpdateLayout();
			var header = Assert.Single(root.Children.OfType<TaskViewDesktopBar>());
			Assert.False(header.CanMove);
			var buttons = header.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Button>());
			Button Named(string label) => Assert.Single(buttons, b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate(label));
			Assert.True(Named("Save workspace").IsEnabled);
			Assert.Equal(saved, Named("Restore workspace").IsEnabled);
			var canvas = Assert.Single(root.Children.OfType<Canvas>());
			var original = Assert.Single(canvas.Children.OfType<TaskViewTile>(), t => t.Source.Title == source.Title);
			var target = original.Target;
			var footer = Assert.Single(root.Children.OfType<StackPanel>());
			Assert.InRange(footer.ActualWidth, 1, width);
			var layout = Assert.IsType<TaskViewSnapBar>(Assert.Single(footer.Children.OfType<Viewbox>()).Child);
			var left = layout.TranslatePoint(new Point(12, 20), canvas);
			Assert.Equal("Left half", window.PreviewDropTarget(source, left, false)?.Zone?.Label);
			Assert.Equal("Right half", window.PreviewDropTarget(source, new(width - 1, height / 2), true)?.Zone?.Label);
			Assert.Equal("Top left quarter", window.PreviewDropTarget(source, new(1, 10), false)?.Zone?.Label);
			Assert.Equal(3, canvas.Children.Count);
			var middle = new Point(width / 2, height / 2);
			Assert.Null(window.PreviewDropTarget(source, middle, false));
			root.UpdateLayout();
			Assert.True(window.PreviewDropTarget(source, new Point(middle.X + 20, middle.Y), true) is { Zone: null, Desktop: null });
			Assert.True(canvas.IsArrangeValid);
			Assert.Equal(3, canvas.Children.Count);
			window.ClearDrop();
			Assert.Equal(2, canvas.Children.Count);
			window.Populate(bounds, 1, desktops, [source]);
			Assert.Same(original, Assert.Single(canvas.Children.OfType<TaskViewTile>()));
			Assert.NotEqual(target, original.Target);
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
