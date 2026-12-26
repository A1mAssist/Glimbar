using Glimbar.Core.Widgets.Data;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class WidgetPlacementTests
{
	private static readonly WidgetRect WorkArea = new(0, 0, 1000, 800);

	[Fact]
	public void EqualGapsUseNeighbourEdgesRatherThanCentreDistance()
	{
		WidgetRect[] row = [new(350, 80, 150, 110), new(100, 80, 80, 100)];
		var middle = WidgetSnapEngine.SnapMove(new(211, 84, 100, 70), WorkArea, row);
		Assert.Equal(new WidgetRect(215, 80, 100, 70), middle.Bounds);
		Assert.Equal(265, middle.GuideX);
		var end = WidgetPlacementEngine.ResolveDrop(new(664, 85, 120, 60), WorkArea, row, 1);
		Assert.Equal(670, end.Left);
		Assert.Equal(664, WidgetSnapEngine.SnapMove(new(664, 600, 120, 60), WorkArea, row).Bounds.Left);
	}

	[Fact]
	public void ColumnExtendsInEitherDirectionWithHysteresisAndFreePlacement()
	{
		WidgetRect[] column = [new(90, 200, 100, 80), new(90, 320, 100, 120)];
		var desired = new WidgetRect(93, 93, 100, 60);
		var above = WidgetSnapEngine.SnapMove(desired, WorkArea, column);
		Assert.Equal(new WidgetRect(90, 100, 100, 60), above.Bounds);
		Assert.Equal(480, WidgetSnapEngine.SnapMove(desired with { Top = 486 }, WorkArea, column).Bounds.Top);
		Assert.Equal(100, WidgetSnapEngine.SnapMove(desired with { Top = 113 }, WorkArea, column, previous: above.State).Bounds.Top);
		var free = WidgetSnapEngine.SnapMove(desired, WorkArea, column, enabled: false, previous: above.State);
		Assert.Equal(desired, free.Bounds);
		Assert.Equal(WidgetSnapState.None, free.State);
		Assert.Equal(desired, WidgetPlacementEngine.ResolveDrop(desired, WorkArea, column, 1, snap: false));
	}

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
