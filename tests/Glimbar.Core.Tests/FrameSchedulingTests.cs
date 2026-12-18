using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class FrameSchedulingTests
{
	[Fact]
	public void AnimationDelayMatchesPresentationOutcome()
	{
		Assert.Equal(0u, FrameScheduling.AnimationDelay(drewFrame: true, skippedFrame: false));
		Assert.Equal(0u, FrameScheduling.AnimationDelay(drewFrame: true, skippedFrame: true));
		Assert.Equal(4u, FrameScheduling.AnimationDelay(drewFrame: false, skippedFrame: true));
		Assert.Equal(2u, FrameScheduling.AnimationDelay(drewFrame: false, skippedFrame: false));
	}

	[Fact]
	public void IdleDelayShortensNearPointerAndShortHud()
	{
		Assert.Equal(100u, FrameScheduling.IdleDelay(false, 0));
		Assert.Equal(50u, FrameScheduling.IdleDelay(true, 0));
		Assert.Equal(25u, FrameScheduling.IdleDelay(true, 0.025));
		Assert.Equal(1u, FrameScheduling.LimitDelay(100, 0));
	}

	[Fact]
	public void VisibleIdleDelayUsesEarliestPendingConstraint()
	{
		Assert.Equal(20u, FrameScheduling.VisibleIdleDelay(
			pointerNearby: true, hudRemaining: 1, periodicRemaining: 0.02,
			hiddenTaskbarPoll: false, idleFaceDelay: 30, idleFaceMediaDelay: 40,
			snowDelay: 50, flyoutAdjusting: false));
		Assert.Equal(30u, FrameScheduling.VisibleIdleDelay(
			pointerNearby: true, hudRemaining: 1, periodicRemaining: 0.2,
			hiddenTaskbarPoll: false, idleFaceDelay: 30, idleFaceMediaDelay: 40,
			snowDelay: 50, flyoutAdjusting: true));
		Assert.Equal(100u, FrameScheduling.VisibleIdleDelay(
			pointerNearby: false, hudRemaining: 1, periodicRemaining: null,
			hiddenTaskbarPoll: true, idleFaceDelay: 500, idleFaceMediaDelay: 500,
			snowDelay: 500, flyoutAdjusting: false));
	}

	[Fact]
	public void DormantDelayPrefersPointerPollThenFocusThenHud()
	{
		Assert.Equal(100u, FrameScheduling.DormantDelay(true, true, 0.01));
		Assert.Equal(250u, FrameScheduling.DormantDelay(false, true, 0.01));
		Assert.Equal(40u, FrameScheduling.DormantDelay(false, false, 0.04));
		Assert.Equal(1000u, FrameScheduling.DormantDelay(false, false, 0));
	}
}
