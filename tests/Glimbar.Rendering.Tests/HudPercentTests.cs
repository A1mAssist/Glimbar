using Glimbar.Rendering.Painters;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class HudPercentTests
{
	[Theory]
	[InlineData(-0.2f, 0)]
	[InlineData(0f, 0)]
	[InlineData(0.004f, 0)]
	[InlineData(0.005f, 1)]
	[InlineData(0.58f, 58)]
	[InlineData(0.999f, 100)]
	[InlineData(1f, 100)]
	[InlineData(1.2f, 100)]
	public void RoundsAndClampsToWholePercents(float level, int expected)
	{
		Assert.Equal(expected, HudPainter.LevelPercent(level));
	}
}
