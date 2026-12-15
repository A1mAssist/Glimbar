using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Tests;

public sealed class PingStatsTests
{
	[Fact]
	public void NoSamplesAndAllLostHaveDifferentLossRates()
	{
		var empty = PingStats.Empty;
		Assert.False(empty.HasData);
		Assert.Null(empty.Last);
		Assert.Null(empty.Average);
		Assert.Null(empty.Jitter);
		Assert.Equal(0, empty.Loss);
		Assert.Equal(PingQuality.Lost, empty.Quality);

		var lost = empty.WithSample(null).WithSample(null);
		Assert.True(lost.HasData);
		Assert.Null(lost.Last);
		Assert.Null(lost.Average);
		Assert.Null(lost.Jitter);
		Assert.Equal(100, lost.Loss);
		Assert.Equal(PingQuality.Lost, lost.Quality);
	}

	[Fact]
	public void AverageAndJitterUseSuccessfulSamplesAcrossGaps()
	{
		var first = PingStats.Empty.WithSample(10).WithSample(null);
		Assert.Null(first.Jitter);
		Assert.Equal(10d, first.Average);

		var stats = first.WithSample(40).WithSample(25).WithSample(null);
		Assert.Equal(25d, stats.Average);
		Assert.Equal(22.5d, stats.Jitter);
		Assert.Equal(40, stats.Loss);
		Assert.Null(stats.Last);
		Assert.Equal(PingQuality.Lost, stats.Quality);
	}

	[Fact]
	public void RollingWindowCountsLossesAndLeavesEarlierSnapshotsIntact()
	{
		var stats = PingStats.Empty;
		for (int i = 1; i <= 31; i++)
			stats = stats.WithSample(i);

		var next = stats.WithSample(null);
		next.Deconstruct(out var samples);
		Assert.Equal(30, PingStats.MaxSamples);
		Assert.Equal(Enumerable.Range(2, 30).Select(i => (double?)i), stats.Samples);
		Assert.Equal(Enumerable.Range(3, 29).Select(i => (double?)i).Append(null), samples);
		Assert.Equal(100d / 30, next.Loss);
		Assert.True(Assert.IsAssignableFrom<IList<double?>>(samples).IsReadOnly);
		Assert.Empty(PingStats.Empty.Samples);
	}

	[Theory]
	[InlineData(0, PingQuality.Good)]
	[InlineData(49.99, PingQuality.Good)]
	[InlineData(50, PingQuality.Fair)]
	[InlineData(99.99, PingQuality.Fair)]
	[InlineData(100, PingQuality.Bad)]
	public void QualityUsesLatestLatency(double milliseconds, PingQuality expected)
	{
		var stats = PingStats.Empty.WithSample(500).WithSample(milliseconds);
		Assert.Equal(expected, stats.Quality);
	}

	[Fact]
	public void FivePercentLossOverridesLatencyUntilTheRateDrops()
	{
		var stats = new PingStats(Enumerable.Repeat<double?>(10, 19).Prepend(null).ToArray());
		Assert.Equal(5, stats.Loss);
		Assert.Equal(PingQuality.Bad, stats.Quality);
		Assert.Equal(PingQuality.Good, stats.WithSample(10).Quality);
		Assert.Equal(PingQuality.Lost, stats.WithSample(null).Quality);
	}
}
