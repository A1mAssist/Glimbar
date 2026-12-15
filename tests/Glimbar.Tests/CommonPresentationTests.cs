using Glimbar.Core.Common;

namespace Glimbar.Tests;

public sealed class CommonPresentationTests
{
	[Fact]
	public void WideRangesIncludeBothEndsAndOverrideLowercaseMetrics()
	{
		foreach (char character in "\u3040\u30FF\u3400\u9FFF\uAC00\uD7A3\uF900\uFAFF")
			Assert.Equal(20f * 0.38f, TextWidthEstimator.EstimateWidth($"a{character}", 20, 14, 10));
		foreach (char character in "\u303F\u3100\u33FF\uA000\uABFF\uD7A4\uF8FF\uFB00")
			Assert.Equal(6f, TextWidthEstimator.EstimateWidth($"a{character}", 20, 14, 10));
		Assert.Equal(7f, TextWidthEstimator.EstimateWidth("", 20, 14, 10));
		Assert.Equal(7f, TextWidthEstimator.EstimateWidth("ABC 123 𠀀", 20, 14, 10));
		Assert.Throws<ArgumentNullException>("words", () => TextWidthEstimator.EstimateWidth(null!, 20, 14, 10));
	}

	[Fact]
	public void RepeatFiresOncePerSlotAtTheInclusiveDeadlineAndRearmsAfterLeaving()
	{
		var gate = new RepeatPressGate();
		Assert.Equal(-1, gate.TryRepeat(-1, 0));
		Assert.Equal(-1, gate.TryRepeat(3, 0));
		Assert.Equal(-1, gate.TryRepeat(3, Math.BitDecrement(0.7)));
		Assert.Equal(3, gate.TryRepeat(3, 0.7));
		Assert.Equal(-1, gate.TryRepeat(3, 2));
		Assert.Equal(-1, gate.TryRepeat(4, 3));
		Assert.Equal(-1, gate.TryRepeat(-1, 4));
		Assert.Equal(-1, gate.TryRepeat(4, 5));
		Assert.Equal(4, gate.TryRepeat(4, 6));
	}

	[Fact]
	public void RevealCanReverseMidFrameAndClampsLargeOrInvalidDeltas()
	{
		var start = BarReveal.RevealStart;
		Assert.True(start.Moving);
		Assert.False(start.Gone);
		Assert.Equal(start, start.Advance(double.NaN));
		Assert.Equal(start, start.Advance(-1));
		var revealing = start.Advance(4);
		Assert.Equal(1.0 / 30 / 0.22, revealing.Progress);
		var hiding = revealing.StartHiding(true);
		Assert.Equal(revealing.Progress, hiding.Progress);
		Assert.False(hiding.Up);
		Assert.True(hiding.Advance(1).Gone);
		Assert.Equal(BarReveal.CreateFullyShown(), hiding.StartShowing(false));
		Assert.True(revealing.StartHiding(false).Gone);
		Assert.Equal(12, new BarReveal(0.5, true).GetFadedHeight(100));
		Assert.Equal(0, start.GetFadedHeight(-1));
	}

	[Fact]
	public void VideoPlacementKeepsCoverScaleAndScreenCoordinates()
	{
		var screen = new ScreenRect(-400, 20, 0, 220);
		Assert.Equal(new VideoPlacement(4, -400, -80), ScreenVideoGeometry.ComputePlacement(100, 100, screen));
		Assert.Equal(new VideoPlacement(1, -400, 20), ScreenVideoGeometry.ComputePlacement(0, 100, screen));
	}
}
