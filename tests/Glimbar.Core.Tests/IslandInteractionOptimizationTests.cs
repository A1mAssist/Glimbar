using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Rules;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class IslandInteractionOptimizationTests
{
	[Fact]
	public void HoverDelaysUseEachConfiguredDelayAndReduceMotionSettlesImmediately()
	{
		HoverDelays delays = HoverDelays.FromMilliseconds(150, 250, 700);

		Assert.Equal(0.15, delays.Normal, 3);
		Assert.Equal(0.25, delays.Slim, 3);
		Assert.Equal(0.7, delays.Overlay, 3);
		Assert.Equal(delays.Slim, delays.Hidden);
		Assert.False(HoverDelays.HasSettled(1.0, 1.19, immediate: false));
		Assert.True(HoverDelays.HasSettled(1.0, 1.21, immediate: false));
		Assert.True(HoverDelays.HasSettled(1.0, 1.01, immediate: false, reduceMotion: true));
		Assert.Equal(0.0, HoverDelays.FromMilliseconds(0, 0, 0).Overlay, 3);
	}

	[Fact]
	public void ControlAvoidanceMovesOnlyEnoughToClearCaptionButtonsAndStaysInBounds()
	{
		PixelRect[] caption = [new(880, 0, 120, 32)];

		int clearRight = IslandControlAvoidance.FindLeft(760, 28, 0, 120, 32, caption, 0, 900, gap: 8);
		Assert.Equal(880 - 8 - 120 - 28, clearRight);
		Assert.True(clearRight + 28 + 120 <= 880 - 8);

		Assert.Equal(450, IslandControlAvoidance.FindLeft(450, 28, 80, 120, 32, caption, 0, 900, gap: 8));
		Assert.Equal(0, IslandControlAvoidance.FindLeft(0, 28, 0, 120, 32, caption, 0, 900, gap: 8));
	}

	[Fact]
	public void PixelShiftWalksZeroToPositiveToNegativeAndBack()
	{
		long step = IslandPixelShift.StepIntervalMilliseconds;
		int[] expected = [0, 1, 2, 3, 2, 1, 0, -1, -2, -3, -2, -1, 0];
		for (int index = 0; index < expected.Length; index++)
			Assert.Equal(expected[index], IslandPixelShift.OffsetAt(index * step));
	}

	[Fact]
	public void PixelShiftClockHoldsWhileInteractionPausesAndResetsWhenDisabled()
	{
		var clock = new IslandPixelShiftClock();
		Assert.False(clock.Advance(0, eligible: true));
		Assert.True(clock.Advance(45, eligible: true));
		Assert.Equal(1, clock.Offset);
		Assert.True(clock.Advance(90, eligible: true));
		Assert.Equal(2, clock.Offset);

		Assert.False(clock.Advance(300, eligible: false));
		Assert.Equal(2, clock.Offset);
		Assert.False(clock.Advance(301, eligible: true));
		Assert.True(clock.Advance(346, eligible: true));
		Assert.Equal(3, clock.Offset);

		Assert.True(clock.Reset());
		Assert.Equal(0, clock.Offset);
	}
}
