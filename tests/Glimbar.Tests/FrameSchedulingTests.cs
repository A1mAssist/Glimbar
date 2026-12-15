using Glimbar.App;

namespace Glimbar.Tests;

public sealed class FrameSchedulingTests
{
	[Fact]
	public void InitialFrameIsRequestedAndInvalidationsDuringADrawSurvive()
	{
		var redraw = new RedrawRequest();
		Assert.True(redraw.Consume());
		Assert.False(redraw.Consume());
		Parallel.For(0, 32, _ => redraw.Request());
		Assert.True(redraw.Consume());
		Assert.False(redraw.Consume());
		redraw.Request();
		Assert.True(redraw.Consume());
	}

	[Theory]
	[InlineData(true, true, 0)]
	[InlineData(true, false, 0)]
	[InlineData(false, true, 4)]
	[InlineData(false, false, 2)]
	public void AnimationWaitDependsOnPresentation(bool drew, bool skipped, int milliseconds) =>
		Assert.Equal((uint)milliseconds, FrameScheduling.AnimationDelay(drew, skipped));

	[Theory]
	[InlineData(false, -1, 100)]
	[InlineData(true, 1, 50)]
	[InlineData(false, 0.025, 25)]
	[InlineData(true, 0.025, 25)]
	[InlineData(false, 0.0003, 1)]
	public void IdleWaitRespectsTheHudDeadline(bool near, double hud, int expected) =>
		Assert.Equal((uint)expected, FrameScheduling.IdleDelay(near, hud));

	[Fact]
	public void SnapshotsReuseOnlyIdenticalInstancesAndAreIndependentOfLaterEdits()
	{
		var item = new Row(1);
		var current = new List<Row> { item };
		var previous = IslandController.SnapshotItems(current, Array.Empty<Row>());
		Assert.Same(previous, IslandController.SnapshotItems(current, previous));
		current[0] = new Row(1);
		var next = IslandController.SnapshotItems(current, previous);
		Assert.NotSame(previous, next);
		Assert.Same(current[0], next[0]);
		current.Clear();
		Assert.Same(item, Assert.Single(previous));
		Assert.Single(next);
	}

	private sealed record Row(int Id);
}
