using Glimbar.App;
using Glimbar.Scene;

namespace Glimbar.Tests;

public sealed class HudLogWindowTests
{
	[Theory]
	[InlineData(0L)]
	[InlineData(3_000_000_000L)]
	public void BudgetResetsTenMinutesAfterTheFirstEvent(long start)
	{
		var log = new HudLogWindow();
		for (int i = 0; i < 24; i++)
			Assert.True(log.Record(HudKind.Volume, start + 2000 * i, out _));
		Assert.False(log.Record(HudKind.Volume, start + 599_998, out _));
		Assert.False(log.Record(HudKind.Brightness, start + 599_999, out _));
		Assert.True(log.Record(HudKind.Copied, start + 600_000, out var summary));
		Assert.Equal("Volume 1, Brightness 1", summary);
		Assert.True(log.Record(HudKind.Volume, start + 1_200_000, out summary));
		Assert.Null(summary);
	}

	[Fact]
	public void RepeatDebounceUsesTheLastEventAndDoesNotSpendTheBudget()
	{
		var log = new HudLogWindow();
		Assert.True(log.Record(HudKind.Volume, 0, out _));
		for (int i = 1; i <= 25; i++)
			Assert.False(log.Record(HudKind.Volume, i * 1999, out _));
		Assert.True(log.Record(HudKind.Volume, 25 * 1999 + 2000, out _));
		Assert.True(log.Record(HudKind.Brightness, 25 * 1999 + 2000, out _));
	}
}
