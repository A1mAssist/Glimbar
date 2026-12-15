using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Motion;

namespace Glimbar.Tests;

public sealed class HoverGeometryTests
{
	[Theory]
	[InlineData(-1, 0, 0.4, 0.6)]
	[InlineData(150, 0.15, 0.4, 0.6)]
	[InlineData(500, 0.5, 0.5, 0.6)]
	[InlineData(1501, 1.5, 1.5, 1.5)]
	public void DelaysClampBeforeApplyingModeMinimums(int milliseconds, double normal, double slim, double overlay)
	{
		var delays = HoverDelays.FromMilliseconds(milliseconds);
		Assert.Equal(new HoverDelays(normal, slim, overlay), delays);
		Assert.Equal(slim, delays.Hidden);
	}

	[Fact]
	public void SettleIncludesTheThresholdAndImmediateBypassesIt()
	{
		Assert.False(HoverDelays.HasSettled(0, Math.BitDecrement(0.2), false));
		Assert.True(HoverDelays.HasSettled(0, 0.2, false));
		Assert.True(HoverDelays.HasSettled(1, 0, true));
	}

	[Fact]
	public void IslandAndEdgeStripAreSeparateInclusiveTargetsWithSlackOnlyAfterEntry()
	{
		var zone = new HoverZone(new StageRect(10, 5, 20, 30), false, 2, 4, new StageRect(40, 0, 45, 2));
		Assert.True(zone.Contains(10, 5));
		Assert.True(zone.Contains(20, 9));
		Assert.False(zone.Contains(20, MathF.BitIncrement(9)));
		Assert.False(zone.Contains(10, 0));
		Assert.False(zone.Contains(9, 5));
		Assert.True(zone.Contains(45, 2));
		Assert.False(zone.Contains(46, 2));

		var hovered = zone with { Hovered = true };
		Assert.True(hovered.Contains(8, -2));
		Assert.True(hovered.Contains(22, 11));
		Assert.False(hovered.Contains(22, 12));
		Assert.True(hovered.Contains(47, 4));
		Assert.False(hovered.Contains(30, 2));
		var full = new HoverZone(new StageRect(10, -4, 20, 30), true, 2);
		Assert.True(full.Contains(10, -6));
		Assert.True(full.Contains(22, 32));
		Assert.False(full.Contains(23, 32));
	}

	[Fact]
	public void OnlyVerticallyOverlappingNeighborsWithinTwoPixelsDisplaceASideAnchor()
	{
		var screen = new PixelRect(0, 0, 800, 600);
		var left = new PixelRect(-802, 599, 800, 600);
		var right = new PixelRect(802, -599, 800, 600);
		Assert.Equal(IslandEdge.Top, IslandEdgeGeometry.AdjustEdge(IslandEdge.Left, screen, [left]));
		Assert.Equal(IslandEdge.Top, IslandEdgeGeometry.AdjustEdge(IslandEdge.Right, screen, [right]));
		Assert.Equal(IslandEdge.Left, IslandEdgeGeometry.AdjustEdge(IslandEdge.Left, screen,
			[screen, right, left with { Top = 600 }, left with { Left = -803 }]));
		Assert.Equal(IslandEdge.Top, IslandEdgeGeometry.AdjustEdge(IslandEdge.Top, screen, [left, right]));
	}

	[Fact]
	public void SideAnchorClampsTheWindowButKeepsTheRequestedCentreRelativeToIt()
	{
		var screen = new PixelRect(-800, -10, 800, 101);
		Assert.Equal((-805, -10, 0), IslandEdgeGeometry.GetAnchor(IslandEdge.Left, screen, 30, 20, 5, -1));
		Assert.Equal((-25, 30, 10), IslandEdgeGeometry.GetAnchor(IslandEdge.Right, screen, 30, 20, 5, 50));
		Assert.Equal((-25, 71, 20), IslandEdgeGeometry.GetAnchor(IslandEdge.Right, screen, 30, 20, 5, 110));
		Assert.Equal((-805, -10, 50), IslandEdgeGeometry.GetAnchor(IslandEdge.Left, screen, 30, 130, 5, 50));
		Assert.Equal(6f, IslandEdgeGeometry.ClampPosition(60, 120, 100, 6));
		Assert.Equal(74f, IslandEdgeGeometry.ClampPosition(100, 20, 100, 6));
	}
}
