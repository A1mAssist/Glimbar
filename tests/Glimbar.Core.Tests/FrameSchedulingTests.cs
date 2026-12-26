using Glimbar.Core.Common;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class FrameSchedulingTests
{
	[Theory]
	[InlineData(144)]
	[InlineData(165)]
	[InlineData(240)]
	public void FasterSurfaceDoesNotStarveOrAccelerateTimedFrames(int refresh)
	{
		foreach (int rate in new[] { 60, 30, 20 })
		{
			double next = double.PositiveInfinity;
			int frames = 0;
			for (int i = 0; i <= refresh * 2; i++)
				if (FrameScheduling.AdvanceAnimation(ref next, i / (double)refresh, 1d / rate)) frames++;
			Assert.Equal(2 * rate, frames);
		}
	}

	[Fact]
	public void AnimationClockRespondsToFasterProfileAndSkipsMissedFrames()
	{
		double next = 0;
		Assert.True(FrameScheduling.AdvanceAnimation(ref next, 1, 0.05));
		Assert.False(FrameScheduling.AdvanceAnimation(ref next, 1.005, 0.02));
		Assert.Equal(1.025, next, 6);
		Assert.True(FrameScheduling.AdvanceAnimation(ref next, 120, 0.02));
		Assert.False(FrameScheduling.AdvanceAnimation(ref next, 120, 0.02));
		Assert.Equal(120.02, next, 6);
		Assert.True(FrameScheduling.AdvanceAnimation(ref next, 120.0398, 0.02));
		Assert.False(FrameScheduling.AdvanceAnimation(ref next, 120.0398, 0.02));
	}

	[Fact]
	public void EventDrivenIdleDoesNotDelayInputHudOrTimedWork()
	{
		static uint Delay(bool near = false, double hud = 0, bool bar = false, double? hover = null, uint snow = 500) =>
			FrameScheduling.VisibleIdleDelay(near, hud, null, bar, 500, 500, snow, false, hover, eventDrivenIdle: true);
		Assert.Equal(250u, Delay());
		Assert.Equal(50u, Delay(near: true));
		Assert.Equal(100u, Delay(bar: true));
		Assert.Equal(25u, Delay(hud: 0.025));
		Assert.Equal(11u, Delay(hover: 0.011));
		Assert.Equal(16u, Delay(snow: 16));
	}

	[Fact]
	public void PetSkipsOnlyInvisibleSubframeChanges()
	{
		var pose = new PetSession(PetKind.Cat).Update(0);
		var later = pose with { FrameProgress = 0.7f };
		Assert.Equal(pose.VisualKey(), later.VisualKey());
		Assert.NotEqual((pose with { Hovered = true }).VisualKey(), (later with { Hovered = true }).VisualKey());
		Assert.NotEqual(pose.VisualKey(), (later with { X = pose.X + .01f }).VisualKey());
		Assert.NotEqual(pose.VisualKey(), (later with { Frame = pose.Frame + 1 }).VisualKey());
		var asleep = pose with { Clip = PetClip.Sleep };
		Assert.NotEqual(asleep.VisualKey(), (asleep with { EffectProgress = 0.1f }).VisualKey());
	}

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
