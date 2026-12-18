using Glimbar.Core.Widgets.Data;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class WidgetPlacementTests
{
	private static readonly WidgetRect WorkArea = new(0, 0, 1000, 800);

	[Fact]
	public void DropClampsToWorkAreaBeforeSnapping()
	{
		WidgetRect result = WidgetPlacementEngine.ResolveDrop(
			new WidgetRect(1200, -100, 200, 100), WorkArea, [], 1.0);

		Assert.Equal(new WidgetRect(800, 0, 200, 100), result);
	}

	[Fact]
	public void FreeDropSnapsToEdgeWithinScaledThreshold()
	{
		WidgetRect atOne = WidgetPlacementEngine.ResolveDrop(
			new WidgetRect(895, 100, 100, 50), WorkArea, [], 1.0);
		WidgetRect atTwo = WidgetPlacementEngine.ResolveDrop(
			new WidgetRect(885, 100, 100, 50), WorkArea, [], 2.0);

		Assert.Equal(900, atOne.Left);
		Assert.Equal(900, atTwo.Left);
	}

	[Fact]
	public void OverlappingDropMovesInsideWorkAreaWithoutOverlap()
	{
		WidgetRect[] others = [new WidgetRect(800, 0, 200, 100)];

		WidgetRect result = WidgetPlacementEngine.ResolveDrop(
			new WidgetRect(790, 20, 200, 100), WorkArea, others, 1.0);

		Assert.False(result.Overlaps(others[0], 0.5));
		Assert.True(result.Left >= WorkArea.Left && result.Right <= WorkArea.Right);
		Assert.True(result.Top >= WorkArea.Top && result.Bottom <= WorkArea.Bottom);
	}

	[Fact]
	public void OverlappingDropFallsBackToLayoutOriginWhenFull()
	{
		WidgetRect[] others = [new WidgetRect(0, 0, 1000, 800)];

		WidgetRect result = WidgetPlacementEngine.ResolveDrop(
			new WidgetRect(790, 20, 200, 100), WorkArea, others, 1.0);

		Assert.Equal(new WidgetRect(24, 24, 200, 100), result);
	}
}
