using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Tests;

public sealed class TaskbarPanelLayoutTests
{
	[Theory]
	[InlineData(200)]
	[InlineData(201)]
	public void CenterOnSlot_HalvesSlotAndPanelWidthsSeparatelyOnANegativeMonitor(int panelWidth)
	{
		int? left = TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(-300, panelWidth, -513, -472, -1920, 0);

		Assert.Equal(-593, left);
	}

	[Theory]
	[InlineData(0, 40, 0)]
	[InlineData(960, 1000, 800)]
	public void CenterOnSlot_KeepsTheWholePanelOnScreen(int slotLeft, int slotRight, int expectedLeft)
	{
		Assert.Equal(expectedLeft, TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(300, 200, slotLeft, slotRight, 0, 1000));
	}

	[Theory]
	[InlineData(397, 400)]
	[InlineData(398, null)]
	[InlineData(402, null)]
	[InlineData(403, 400)]
	public void CenterOnSlot_IgnoresMovesOfAtMostTwoPixels(int currentLeft, int? expectedLeft)
	{
		Assert.Equal(expectedLeft, TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(currentLeft, 200, 480, 520, 0, 1000));
	}

	[Theory]
	[InlineData(true, 300, 0, 60, 60)]
	[InlineData(false, 300, 940, 1000, null)]
	[InlineData(false, 742, 940, 1000, null)]
	[InlineData(false, 743, 940, 1000, 740)]
	public void PlaceBesideBar_AlwaysAlignsOnTheLeftButPreservesAGapOnTheRight(
		bool barOnLeft, int currentLeft, int barLeft, int barRight, int? expectedLeft)
	{
		int? left = TaskbarPanelLayout.GetPanelLeftBesideBar(currentLeft, 200, barOnLeft, barLeft, barRight, 0, 1000);

		Assert.Equal(expectedLeft, left);
	}

	[Theory]
	[InlineData(true, 0, 60, 40)]
	[InlineData(false, 940, 1000, 0)]
	public void PlaceBesideBar_ClampsWidePanelsAtTheOppositeMonitorEdge(
		bool barOnLeft, int barLeft, int barRight, int expectedLeft)
	{
		Assert.Equal(expectedLeft, TaskbarPanelLayout.GetPanelLeftBesideBar(20, 960, barOnLeft, barLeft, barRight, 0, 1000));
	}

	[Theory]
	[InlineData(0, 480, 520, null)]
	[InlineData(200, 520, 520, null)]
	[InlineData(200, 520, 480, null)]
	[InlineData(1000, 480, 520, 0)]
	[InlineData(1001, 480, 520, null)]
	public void HorizontalPlacement_RequiresAPositiveSlotAndAPanelThatFits(
		int panelWidth, int slotLeft, int slotRight, int? expectedLeft)
	{
		Assert.Equal(expectedLeft, TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(300, panelWidth, slotLeft, slotRight, 0, 1000));
		Assert.Equal(expectedLeft, TaskbarPanelLayout.GetPanelLeftBesideBar(300, panelWidth, true, slotLeft, slotRight, 0, 1000));
	}

	[Theory]
	[InlineData(99, 100, false)]
	[InlineData(100, 99, false)]
	[InlineData(100, 100, true)]
	public void PanelAndWindowRegion_RequireAtLeastOneHundredPixelsPerAxis(int width, int height, bool eligible)
	{
		var panel = new PanelPlace(-500, 50, -500 + width, 50 + height);
		var region = new PanelPlace(0, 60, 90, 100);

		Assert.Equal(eligible, TaskbarPanelLayout.IsLargeEnoughForPlacement(panel));
		Assert.Equal(eligible, TaskbarPanelLayout.GetExpandedWindowRegion(region, null, width, height, 1.5).HasValue);
	}

	[Fact]
	public void MoveToMonitor_AnchorsRightAndRoundsScaledWidthAndVerticalMarginsToEven()
	{
		var panel = new PanelPlace(1500, 111, 1801, 1167);
		var source = new PanelPlace(0, 100, 1920, 1180);
		var target = new PanelPlace(-2560, -200, 0, 1240);

		var result = TaskbarPanelLayout.MapPanelToMonitor(panel, source, 1.5, target, 2.25);

		Assert.Equal(new PanelPlace(-452, -184, 0, 1220), result);
	}

	[Fact]
	public void MoveToMonitor_CapsScaledWidthAndClipsNegativeMargins()
	{
		var panel = new PanelPlace(300, -10, 1000, 850);
		var source = new PanelPlace(0, 0, 1000, 800);
		var target = new PanelPlace(1000, 100, 1800, 820);

		Assert.Equal(target, TaskbarPanelLayout.MapPanelToMonitor(panel, source, 1, target, 1.25));
	}

	[Theory]
	[InlineData(0, 1.5)]
	[InlineData(1.5, -1)]
	public void MoveToMonitor_PreservesPixelMeasurementsWhenEitherScaleIsInvalid(double sourceScale, double targetScale)
	{
		var panel = new PanelPlace(101, 44, 401, 660);
		var source = new PanelPlace(0, 0, 800, 720);
		var target = new PanelPlace(800, 100, 1824, 868);

		var result = TaskbarPanelLayout.MapPanelToMonitor(panel, source, sourceScale, target, targetScale);

		Assert.Equal(new PanelPlace(1524, 144, 1824, 808), result);
	}

	[Fact]
	public void ExpandRegion_RoundsHeightUpFromTheBottomAndSkipsTheLastAppliedRegion()
	{
		var original = new PanelPlace(10, 45, 180, 126);
		var expanded = new PanelPlace(0, 98, 320, 200);

		Assert.Equal(expanded, TaskbarPanelLayout.GetExpandedWindowRegion(original, null, 320, 200, 1.25));
		Assert.Null(TaskbarPanelLayout.GetExpandedWindowRegion(expanded, expanded, 320, 200, 1.25));
	}

	[Fact]
	public void ExpandRegion_StopsAtTheWindowHeightEvenWithoutAPreviousRegion()
	{
		var original = new PanelPlace(8, 20, 299, 198);
		var fullWindow = new PanelPlace(0, 0, 320, 200);

		Assert.Equal(fullWindow, TaskbarPanelLayout.GetExpandedWindowRegion(original, null, 320, 200, 1.5));
		Assert.Null(TaskbarPanelLayout.GetExpandedWindowRegion(fullWindow, null, 320, 200, 1.5));
	}

	[Theory]
	[InlineData(70, 90, 1)]
	[InlineData(70, 90, 0.75)]
	[InlineData(10, 90, 1.5)]
	[InlineData(70, 20, 1.5)]
	public void ExpandRegion_RequiresAnAreaAndAnIncreaseInScale(int right, int bottom, double scale)
	{
		var region = new PanelPlace(10, 20, right, bottom);

		Assert.Null(TaskbarPanelLayout.GetExpandedWindowRegion(region, null, 320, 200, scale));
	}
}
