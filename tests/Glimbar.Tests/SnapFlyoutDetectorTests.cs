using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class SnapFlyoutDetectorTests
{
	private static NativeRect Rect(int left, int top, int right, int bottom) =>
		new() { Left = left, Top = top, Right = right, Bottom = bottom };

	[Fact]
	public void FlyoutOverTheIslandOverlaps()
	{
		Assert.True(SnapFlyoutDetector.Overlaps(Rect(0, 0, 2560, 540), Rect(1121, 0, 1439, 63)));
	}

	[Fact]
	public void FlyoutBelowOrBesideTheIslandDoesNotOverlap()
	{
		Assert.False(SnapFlyoutDetector.Overlaps(Rect(0, 63, 2560, 540), Rect(1121, 0, 1439, 63)));
		Assert.False(SnapFlyoutDetector.Overlaps(Rect(1439, 0, 2560, 540), Rect(1121, 0, 1439, 63)));
	}

	[Fact]
	public void EmptyRectsNeverOverlap()
	{
		Assert.False(SnapFlyoutDetector.Overlaps(Rect(0, 0, 0, 0), Rect(1121, 0, 1439, 63)));
		Assert.False(SnapFlyoutDetector.Overlaps(Rect(0, 0, 2560, 540), Rect(1121, 0, 1121, 63)));
	}
}
