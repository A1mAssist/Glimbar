using Glimbar.Core.Input;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TouchpadGestureTests
{
	private readonly TouchpadGestureRecognizer _pad = new();

	private static TouchpadContact[] Contacts(int count, double dx = 0, double dy = 0) =>
		Enumerable.Range(0, count).Select(i => new TouchpadContact((uint)(i * 7), 30 + 14 * i + dx, 42 + dy)).ToArray();

	private TouchpadGesture? Frame(int ms, params TouchpadContact[] points) =>
		_pad.ProcessReport(unchecked((ushort)(ms * 10)), points.Length, points);

	[Fact]
	public void PendingMotionCanBeDroppedOnlyWithinOneSwipeAndNeverBeforeCommit()
	{
		var move = new TouchpadGesture(3, TouchpadDirection.Up, TouchpadPhase.Update, 0.5);
		var cancel = move with { Phase = TouchpadPhase.Cancel };
		var commit = move with { Phase = TouchpadPhase.Commit };
		Assert.True(move.IsSupersededBy(move with { Progress = 0.7 }));
		Assert.True(move.IsSupersededBy(cancel));
		Assert.False(move.IsSupersededBy(commit));
		Assert.False(move.IsSupersededBy(move with { Fingers = 4 }));
		Assert.False(move.IsSupersededBy(move with { Direction = TouchpadDirection.Down }));
		Assert.False(commit.IsSupersededBy(move));
		Assert.False(cancel.IsSupersededBy(move));
	}

	[Theory]
	[InlineData(3, 0, -13, TouchpadDirection.Up)]
	[InlineData(4, 0, 13, TouchpadDirection.Down)]
	[InlineData(3, -13, 0, TouchpadDirection.Left)]
	[InlineData(4, 13, 0, TouchpadDirection.Right)]
	public void SlowSwipeTracksIdsAcrossSlotReorderingAndCommitsOnlyAfterLift(int count, int x, int y, TouchpadDirection direction)
	{
		Assert.Null(Frame(0, Contacts(count)));
		Assert.Null(Frame(10, Contacts(count, x / 4, y / 4)));
		var update = Frame(100, Contacts(count, x / 2, y / 2).Reverse().ToArray());
		Assert.Equal(TouchpadPhase.Update, update?.Phase);
		Assert.Equal(direction, update?.Direction);
		Assert.InRange(update!.Value.Progress, 0.01, 0.99);
		Assert.True(Frame(240, Contacts(count, x, y))?.Progress > update.Value.Progress);
		var lifted = Contacts(count, x, y);
		lifted[0] = lifted[0] with { Tip = false };
		Assert.Null(Frame(270, lifted));
		Assert.Equal(new TouchpadGesture(count, direction, TouchpadPhase.Commit, 1), Frame(300));
		Assert.False(_pad.HasPendingInput);
		Assert.Null(Frame(310));
	}

	[Theory]
	[InlineData(45, TouchpadPhase.Commit)]
	[InlineData(120, TouchpadPhase.Cancel)]
	public void OnlyAFlickCommitsAShortSwipe(int liftMs, TouchpadPhase phase)
	{
		Frame(0, Contacts(3));
		Assert.Equal(TouchpadPhase.Update, Frame(35, Contacts(3, 6))?.Phase);
		Assert.Equal(phase, Frame(liftMs)?.Phase);
	}

	[Fact]
	public void RetractionReducesProgressEvenPastFullTravelAndNeverChangesDirection()
	{
		Frame(0, Contacts(4));
		Assert.Equal(1, Frame(50, Contacts(4, 0, -20))?.Progress);
		Assert.Null(Frame(60, Contacts(4, 0, -28)));
		var retreat = Frame(80, Contacts(4, 0, -23));
		Assert.Equal(TouchpadDirection.Up, retreat?.Direction);
		Assert.InRange(retreat!.Value.Progress, 0.01, 0.99);
		Assert.Equal(new TouchpadGesture(4, TouchpadDirection.Up, TouchpadPhase.Cancel, 0), Frame(110));
		Frame(200, Contacts(3));
		Frame(230, Contacts(3, -8));
		Assert.Equal(new TouchpadGesture(3, TouchpadDirection.Left, TouchpadPhase.Cancel, 0), Frame(250, Contacts(3, 2)));
		Assert.Null(Frame(280, Contacts(3, 15)));
		Assert.Null(Frame(290));
	}

	[Fact]
	public void OneLaggingFingerDoesNotCancelHorizontalSwipe()
	{
		TouchpadContact[] start = Contacts(3);
		Assert.Null(Frame(0, start));
		var update = Frame(20,
		[
			start[0] with { X = start[0].X + 4 },
			start[1] with { X = start[1].X + 4 },
			start[2]
		]);
		Assert.Equal(TouchpadPhase.Update, update?.Phase);
		Assert.Equal(TouchpadDirection.Right, update?.Direction);
	}

	[Fact]
	public void HorizontalSwipeTracksPastFullAndSettlesBackBeforeLift()
	{
		Frame(0, Contacts(3));
		Assert.Equal(TouchpadDirection.Left, Frame(30, Contacts(3, -8))?.Direction);
		var far = Frame(120, Contacts(3, -45));
		Assert.Equal(1, far?.Progress);
		Assert.Equal(45, far!.Value.Distance, 3);
		var back = Frame(180, Contacts(3, -14));
		Assert.Equal(TouchpadDirection.Left, back?.Direction);
		Assert.InRange(back!.Value.Progress, 0.01, 0.99);
		Assert.Equal(14, back.Value.Distance, 3);
		Assert.Equal(new TouchpadGesture(3, TouchpadDirection.Left, TouchpadPhase.Commit, 1), Frame(200));
	}

	[Fact]
	public void LateFourthFingerReplacesMovingThreeFingerPreview()
	{
		Frame(0, Contacts(3));
		var preview = Frame(60, Contacts(3, 0, -5));
		Assert.Equal((3, TouchpadDirection.Up, TouchpadPhase.Update), (preview?.Fingers, preview?.Direction, preview?.Phase));
		Assert.Equal(new TouchpadGesture(3, TouchpadDirection.Up, TouchpadPhase.Cancel, 0),
			Frame(160, Contacts(4, 0, -7)));
		var four = Frame(210, Contacts(4, 0, -19));
		Assert.Equal(4, four?.Fingers);
		Assert.Equal(TouchpadDirection.Up, four?.Direction);
		Assert.Equal(TouchpadPhase.Update, four?.Phase);
		Assert.Equal(new TouchpadGesture(4, TouchpadDirection.Up, TouchpadPhase.Commit, 1), Frame(230));
	}

	[Theory]
	[InlineData(3)]
	[InlineData(4)]
	public void StaggeredTapUsesPeakFingerCountAndTipSwitchNotReportedCount(int count)
	{
		Frame(0, Contacts(1));
		Frame(14, Contacts(3));
		Frame(29, Contacts(count));
		Frame(53, Contacts(count, 0.6));
		Frame(70, Contacts(2));
		Assert.Equal(new TouchpadGesture(count, TouchpadDirection.Tap, TouchpadPhase.Commit, 1),
			Frame(90, Contacts(2).Select(p => p with { Tip = false, Confidence = false }).ToArray()));
	}

	[Fact]
	public void EarlyFourthContactReplacesTheThreeFingerPreviewAndOnlyFourCommits()
	{
		Frame(0, Contacts(3));
		Assert.Equal(TouchpadPhase.Update, Frame(26, Contacts(3, 0, -3))?.Phase);
		Assert.Equal(new TouchpadGesture(3, TouchpadDirection.Up, TouchpadPhase.Cancel, 0), Frame(39, Contacts(4, 0, -4)));
		Assert.Equal(4, Frame(77, Contacts(4, 0, -16))?.Fingers);
		Assert.Equal(new TouchpadGesture(4, TouchpadDirection.Up, TouchpadPhase.Commit, 1), Frame(99));
	}

	[Fact]
	public void TrailingFingerDoesNotLoseAFullSwipeOrConsumeTheNextOne()
	{
		Frame(0, Contacts(4));
		Frame(55, Contacts(4, 0, -16));
		Assert.Null(Frame(60, Contacts(3, 0, -16)));
		Assert.Equal(new TouchpadGesture(4, TouchpadDirection.Up, TouchpadPhase.Commit, 1), Frame(164, Contacts(1, 0, -16)));
		Assert.Null(Frame(175, Contacts(3)));
		Assert.Null(Frame(185));
		Frame(205, Contacts(4));
		Frame(229, Contacts(4, 0, -9));
		Assert.Equal(new TouchpadGesture(4, TouchpadDirection.Up, TouchpadPhase.Commit, 1), Frame(247));
	}

	[Fact]
	public void HybridReportsWaitForAllSlotsAndUseRollingScanTime()
	{
		var start = Contacts(3);
		var moved = Contacts(3, 0, 9);
		Assert.Null(_pad.ProcessReport(65400, 3, start[..2]));
		Assert.True(_pad.HasPendingInput);
		Assert.Null(_pad.ProcessReport(65400, 0, [start[2], default]));
		Assert.Null(_pad.ProcessReport(164, 3, moved[..2]));
		Assert.Equal(TouchpadDirection.Down, _pad.ProcessReport(164, 0, [moved[2], default])?.Direction);
		Assert.Null(_pad.ProcessReport(300, 3, [default, default]));
		Assert.Equal(TouchpadPhase.Commit, _pad.ProcessReport(300, 0, [default, default])?.Phase);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(5)]
	public void UnsupportedCountsDoNotBecomeGestures(int count)
	{
		Assert.Null(Frame(0, Contacts(count)));
		Assert.Null(Frame(40, Contacts(count, 12)));
		Assert.Null(Frame(60));
	}

	[Fact]
	public void MotionOfOneFingerPinchJitterLongHoldAndButtonClickDoNotTapOrSwipe()
	{
		var points = Contacts(3);
		Frame(0, points);
		Assert.Null(Frame(30, points[0] with { X = 55 }, points[1], points[2]));
		Assert.Null(Frame(60, points[0] with { X = 22 }, points[1], points[2] with { X = 66 }));
		Assert.Null(Frame(70, points));
		Assert.Null(Frame(80));
		Frame(100, points);
		Assert.Null(Frame(111));
		Frame(140, points);
		Frame(275, points);
		Assert.Null(Frame(410));
		Frame(440, points);
		Assert.Null(_pad.ProcessReport(4790, 3, points, buttonPressed: true));
		Assert.Null(Frame(520));
	}

	[Theory]
	[InlineData("palm")]
	[InlineData("pinch")]
	[InlineData("duplicate")]
	[InlineData("replacement")]
	[InlineData("fourth")]
	[InlineData("timeout")]
	[InlineData("lost-report")]
	[InlineData("orphan")]
	[InlineData("unplug")]
	public void InterruptedSwipeCancelsOnceAndRearmsAfterLift(string interruption)
	{
		Frame(0, Contacts(3));
		var points = Contacts(3, 12);
		Assert.Equal(TouchpadPhase.Update, Frame(40, points)?.Phase);
		if (interruption == "lost-report")
			Assert.Null(_pad.ProcessReport(500, 3, points[..1]));
		var result = interruption switch
		{
			"palm" => Frame(60, points[0], points[1], points[2] with { Confidence = false }),
			"pinch" => Frame(60, points[0] with { X = 29 }, points[1], points[2] with { X = 83 }),
			"duplicate" => Frame(60, points[0], points[1], points[1]),
			"replacement" => Frame(60, points[0], points[1], points[2] with { Id = 95 }),
			"fourth" => Frame(60, Contacts(4, 12)),
			"timeout" => Frame(250),
			"lost-report" => Frame(60, points),
			"orphan" => _pad.ProcessReport(600, 0, points[..1]),
			"unplug" => _pad.Cancel(),
			_ => throw new ArgumentOutOfRangeException(nameof(interruption))
		};
		Assert.Equal(new TouchpadGesture(3, TouchpadDirection.Right, TouchpadPhase.Cancel, 0), result);
		if (interruption is "lost-report" or "orphan")
			Assert.Null(Frame(220, points));
		Assert.Null(Frame(260));
		Assert.False(_pad.HasPendingInput);
		Frame(300, Contacts(4));
		Assert.Equal(TouchpadDirection.Tap, Frame(345)?.Direction);
	}
}
