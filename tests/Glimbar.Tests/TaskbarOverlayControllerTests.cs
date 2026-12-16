using System.Reflection;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class TaskbarOverlayControllerTests
{
	[Fact]
	public void DockSwell_ReusesOnlyPrivateGeometryAndClearsOldWidthsWhenMoving()
	{
		using var bar = new TaskbarOverlayController();
		var app = new TaskbarSlot(TaskbarSlotKind.App, 42);
		var spacer = new TaskbarSlot(TaskbarSlotKind.Clock, 120);
		var layout = TaskbarLayoutBuilder.ArrangeSlots([app, spacer, app]);
		bar.ApplyArrangement(layout);
		bar.ConfigureDockSwell(true, 140);
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		var center = typeof(TaskbarOverlayController).GetField("_swellCenter", flags)!;
		typeof(TaskbarOverlayController).GetField("_swellAmount", flags)!.SetValue(bar, 1f);
		var read = typeof(TaskbarOverlayController).GetMethod("GetDockSwell", flags)!.CreateDelegate<Func<DockSwell?>>(bar);

		DockSwell Move(float x)
		{
			center.SetValue(bar, x);
			var actual = Assert.IsType<DockSwell>(read());
			var expected = TaskbarLayoutMetrics.BuildDockSwell(layout, x, 1f, 140);
			Assert.NotSame(expected.Scales, actual.Scales);
			Assert.Equal(expected.Scales, actual.Scales);
			Assert.Equal(expected.Offsets, actual.Offsets);
			Assert.Equal(expected.Widths, actual.Widths);
			Assert.Equal((expected.Extra, expected.Peak, expected.Middle), (actual.Extra, actual.Peak, actual.Middle));
			for (int i = 0; i < layout.Slots.Count; i++)
				Assert.Equal(i, TaskbarLayoutMetrics.HitTestDockIndex(layout, actual, expected.Offsets[i] + expected.Widths[i] / 2));
			return actual;
		}

		var first = Move(31f);
		Assert.True(first.Widths[0] > app.Width);
		Assert.Same(first, Move(197f));
		Assert.Equal(app.Width, first.Widths[0]);
		Assert.Equal(0f, Move(600f).Extra);
		layout = TaskbarLayoutBuilder.ArrangeSlots([spacer, app, app]);
		bar.ApplyArrangement(layout);
		Assert.Equal(spacer.Width, Move(600f).Widths[0]);
		layout = TaskbarLayoutBuilder.ArrangeSlots([app]);
		bar.ApplyArrangement(layout);
		Assert.Single(Move(31f).Widths);
		bar.ConfigureDockSwell(false, 140);
		Assert.Null(read());
	}

	[Fact]
	public void WorkAreaPoll_RequiresAnActiveAppBarAndTwoSecondsBetweenPolls()
	{
		var monitor = new TaskbarOverlayController.WorkAreaRestoreMonitor();
		var bounds = new NativeRect { Left = 0, Top = 960, Right = 1920, Bottom = 1000 };

		Assert.False(monitor.TryBeginPoll(1999, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, bounds));
		Assert.True(monitor.TryBeginPoll(2000, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, bounds));
		Assert.False(monitor.TryBeginPoll(3999, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, bounds));
		Assert.True(monitor.TryBeginPoll(4000, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, bounds));
	}

	[Fact]
	public void WorkAreaPoll_SkipsAutoHideReleasedMissingAndEmptyAppBars()
	{
		var monitor = new TaskbarOverlayController.WorkAreaRestoreMonitor();
		var bounds = new NativeRect { Left = 0, Top = 960, Right = 1920, Bottom = 1000 };
		var emptyBounds = new NativeRect { Left = 0, Top = 960, Right = 0, Bottom = 1000 };

		Assert.False(monitor.TryBeginPoll(10_000, autoHideEnabled: true, appBarReleased: false, hasAppBar: true, bounds));
		Assert.False(monitor.TryBeginPoll(10_000, autoHideEnabled: false, appBarReleased: true, hasAppBar: true, bounds));
		Assert.False(monitor.TryBeginPoll(10_000, autoHideEnabled: false, appBarReleased: false, hasAppBar: false, bounds));
		Assert.False(monitor.TryBeginPoll(10_000, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, emptyBounds));
		Assert.True(monitor.TryBeginPoll(10_000, autoHideEnabled: false, appBarReleased: false, hasAppBar: true, bounds));
	}

	[Theory]
	[InlineData(TaskbarEdgeGeometry.Edge.Left, 0, 0, 48, 1080, 46, 0, 1920, 1080, true)]
	[InlineData(TaskbarEdgeGeometry.Edge.Left, 0, 0, 48, 1080, 47, 0, 1920, 1080, false)]
	// Right-edge overlap uses work.Right; work.Bottom=1873 is deliberately held constant.
	[InlineData(TaskbarEdgeGeometry.Edge.Right, 1872, 0, 1920, 1080, 0, 0, 1873, 1873, false)]
	[InlineData(TaskbarEdgeGeometry.Edge.Right, 1872, 0, 1920, 1080, 0, 0, 1874, 1873, true)]
	[InlineData(TaskbarEdgeGeometry.Edge.Right, 1872, 0, 1920, 1080, 0, 0, 1920, 1873, true)]
	[InlineData(TaskbarEdgeGeometry.Edge.Bottom, 0, 1032, 1920, 1080, 0, 0, 1920, 1033, false)]
	[InlineData(TaskbarEdgeGeometry.Edge.Bottom, 0, 1032, 1920, 1080, 0, 0, 1920, 1034, true)]
	public void WorkAreaRestore_UsesTheStripOverlapForItsEdge(
		TaskbarEdgeGeometry.Edge edge,
		int stripLeft,
		int stripTop,
		int stripRight,
		int stripBottom,
		int workLeft,
		int workTop,
		int workRight,
		int workBottom,
		bool overlaps)
	{
		var monitor = new TaskbarOverlayController.WorkAreaRestoreMonitor();
		var bounds = new NativeRect { Left = stripLeft, Top = stripTop, Right = stripRight, Bottom = stripBottom };
		var workArea = (Left: workLeft, Top: workTop, Right: workRight, Bottom: workBottom);

		Assert.Equal(overlaps, monitor.TryBeginRestore(10_000, edge, workArea, bounds));
	}

	[Fact]
	public void WorkAreaRestore_RequiresTenSecondsAndDoesNotThrottleNonOverlappingWorkAreas()
	{
		var monitor = new TaskbarOverlayController.WorkAreaRestoreMonitor();
		var bounds = new NativeRect { Left = 0, Top = 950, Right = 1920, Bottom = 1000 };
		var overlappingWorkArea = (Left: 0, Top: 0, Right: 1920, Bottom: 1000);
		var nonOverlappingWorkArea = (Left: 0, Top: 0, Right: 1920, Bottom: 951);

		Assert.False(monitor.TryBeginRestore(9999, TaskbarEdgeGeometry.Edge.Bottom, overlappingWorkArea, bounds));
		Assert.False(monitor.TryBeginRestore(10_000, TaskbarEdgeGeometry.Edge.Bottom, nonOverlappingWorkArea, bounds));
		Assert.True(monitor.TryBeginRestore(10_000, TaskbarEdgeGeometry.Edge.Bottom, overlappingWorkArea, bounds));
		Assert.False(monitor.TryBeginRestore(19_999, TaskbarEdgeGeometry.Edge.Bottom, overlappingWorkArea, bounds));
		Assert.True(monitor.TryBeginRestore(20_000, TaskbarEdgeGeometry.Edge.Bottom, overlappingWorkArea, bounds));
	}

	[Fact]
	public void WorkAreaRestore_LogsOnlyTheFirstTwelveRecoveries()
	{
		var monitor = new TaskbarOverlayController.WorkAreaRestoreMonitor();

		for (int attempt = 0; attempt < 12; attempt++)
		{
			Assert.True(monitor.ShouldLogRestore());
		}

		Assert.False(monitor.ShouldLogRestore());
	}

	[Fact]
	public void NeedsAnimationFrame_FollowsFlashingAttentionAndReducedMotion()
	{
		using var bar = new TaskbarOverlayController();
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		typeof(TaskbarOverlayController).GetField("_reveal", flags)!
			.SetValue(bar, BarReveal.CreateFullyShown());
		var sceneField = typeof(TaskbarOverlayController).GetField("_lastRenderedScene", flags)!;
		var flashingWindow = new TaskWindow(1, "mail", "Inbox", false, false, true);
		var flashingScene = new TaskbarScene(
			[new TaskbarApp("mail", "Mail", null, [flashingWindow], false)],
			new Dictionary<string, SkiaSharp.SKImage>(), [], default, TaskbarExtras.Empty, DateTime.Now, _ => false);

		sceneField.SetValue(bar, flashingScene);
		Assert.True(bar.NeedsAnimationFrame());
		bar.AdvanceAnimations(1f / 60f, false, default);
		Assert.True(bar.NeedsRedraw);

		bar.ReduceMotion = true;
		Assert.False(bar.NeedsAnimationFrame());
		bar.ReduceMotion = false;

		var quietScene = flashingScene with { Apps = [] };
		sceneField.SetValue(bar, quietScene);
		bar.AdvanceAnimations(1f / 60f, false, default);
		Assert.False(bar.NeedsAnimationFrame());
	}
}
