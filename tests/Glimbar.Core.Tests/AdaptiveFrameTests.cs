using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.UiSupport;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AdaptiveFrameTests
{
	[Fact]
	public void RepeatedDisplaySignalsIgnoreEnumerationOrderButNoticeSecondaryChanges()
	{
		var cache = new ScreenLayoutCache();
		var main = new ScreenFacts("Main", 0, 0, 1920, 1080, true, 96);
		var other = new ScreenFacts("Secondary", -1920, 0, 0, 1080, false, 120);
		cache.Capture([main, other]);
		Assert.True(cache.IsUnchanged([other, main]));
		Assert.False(cache.IsUnchanged([main, other with { Dpi = 144 }]));
		Assert.False(cache.IsUnchanged([main, other with { Device = "New display" }]));
		Assert.False(cache.IsUnchanged([main]));
		cache.Invalidate();
		Assert.False(cache.IsUnchanged([main, other]));
	}

	[Fact]
	public void BackgroundFramesUseTheActualAnimationCadence()
	{
		Assert.Equal(1000d / 240, PerformanceProfile.GetFrameBudgetMs("fluid", 240, 1, false, true), 8);
		Assert.Equal(1000d / 60, PerformanceProfile.GetFrameBudgetMs("fluid", 240, 1, false, false), 8);
		Assert.Equal(1000d / 30, PerformanceProfile.GetFrameBudgetMs("balanced", 144, 1, false, false), 8);
		Assert.Equal(50, PerformanceProfile.GetFrameBudgetMs("fluid", 240, 4, true, false));
		Assert.Equal(1000d / 60, PerformanceProfile.GetFrameBudgetMs("saver", 120, 2, false, true), 8);
	}

	[Fact]
	public void ShortBurstAndFramesWithinBudgetDontThrottle()
	{
		var governor = new ScrollPhysics();
		for (int i = 0; i < 200; i++)
		{
			Assert.Equal(1, governor.GetSubsteps(1, i / 240d, true));
			governor.ObserveFrame(i < 20 ? 8 : 3.9, 1000d / 240, i / 240d, false);
		}
	}

	[Theory]
	[InlineData(30, true)]
	[InlineData(60, false)]
	[InlineData(240, false)]
	public void SustainedPressureSlowsThenRecoversByTime(int hz, bool skipped)
	{
		var governor = new ScrollPhysics();
		double budget = 1000d / hz;
		for (int i = 0; i < hz; i++)
			governor.ObserveFrame(skipped ? 0 : budget + 1, budget, (double)i / hz, skipped);
		Assert.Equal(2, governor.GetSubsteps(1));
		Assert.Equal(4, governor.GetSubsteps(3));
		for (int i = 0; i <= hz / 3; i++)
			governor.ObserveFrame(1, budget, 1 + (double)i / hz, false);
		Assert.False(governor.IsThrottled());
		Assert.False(governor.IsFullRateTrialActive());
	}

	[Theory]
	[InlineData(0.6, true)]
	[InlineData(4.0, false)]
	public void NewInteractionAndLongIdleResumeAtFullRate(double nextAt, bool interactive)
	{
		var governor = new ScrollPhysics();
		for (int i = 0; i < 30; i++) governor.ObserveFrame(20, 16, i / 60d, false);
		Assert.True(governor.IsThrottled());
		Assert.Equal(1, governor.GetSubsteps(1, nextAt, interactive));
		Assert.False(governor.IsThrottled());
	}

	[Fact]
	public void RetryingUnderSustainedLoadBacksOffButNeverSticks()
	{
		var governor = new ScrollPhysics();
		int trials = 0;
		for (int i = 0; i < 18 * 60; i++)
		{
			bool slow = governor.IsThrottled();
			governor.ObserveFrame(20, 16, i / 60d, false);
			if (slow && governor.IsFullRateTrialActive()) trials++;
		}
		Assert.Equal(3, trials);
	}
}
