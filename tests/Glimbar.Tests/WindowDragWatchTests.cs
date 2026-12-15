using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class WindowDragWatchTests
{
	private static NativeRect Rect(int left, int top) =>
		new() { Left = left, Top = top, Right = left + 800, Bottom = top + 600 };

	[Fact]
	public void NoButtonHeldIsNeverADrag()
	{
		var watch = new WindowDragWatch(() => true, () => (1, Rect(0, 0)));
		Assert.False(watch.IsWindowBeingDragged(false, 0));
	}

	[Fact]
	public void SystemMoveLoopIsADrag()
	{
		var watch = new WindowDragWatch(() => true, () => (1, Rect(0, 0)));
		Assert.True(watch.IsWindowBeingDragged(true, 0));
	}

	[Fact]
	public void HeldButtonOverAStillWindowIsNotADrag()
	{
		var watch = new WindowDragWatch(() => false, () => (7, Rect(100, 100)));
		Assert.False(watch.IsWindowBeingDragged(true, 0));
		Assert.False(watch.IsWindowBeingDragged(true, 60));
		Assert.False(watch.IsWindowBeingDragged(true, 120));
	}

	[Fact]
	public void ForegroundWindowMovingIsADragUntilTheButtonIsReleased()
	{
		(nint Window, NativeRect Rect) foreground = (7, Rect(100, 100));
		var watch = new WindowDragWatch(() => false, () => foreground);
		Assert.False(watch.IsWindowBeingDragged(true, 0));
		foreground = (7, Rect(140, 90));
		Assert.False(watch.IsWindowBeingDragged(true, 20));
		Assert.True(watch.IsWindowBeingDragged(true, 60));
		Assert.True(watch.IsWindowBeingDragged(true, 120));
		Assert.False(watch.IsWindowBeingDragged(false, 130));
		Assert.False(watch.IsWindowBeingDragged(true, 140));
	}

	[Fact]
	public void AnotherWindowTakingTheForegroundIsNotMovement()
	{
		(nint Window, NativeRect Rect) foreground = (7, Rect(100, 100));
		var watch = new WindowDragWatch(() => false, () => foreground);
		Assert.False(watch.IsWindowBeingDragged(true, 0));
		foreground = (9, Rect(300, 300));
		Assert.False(watch.IsWindowBeingDragged(true, 60));
		Assert.False(watch.IsWindowBeingDragged(true, 120));
	}

	[Fact]
	public void OnePixelJitterIsNotMovement()
	{
		(nint Window, NativeRect Rect) foreground = (7, Rect(100, 100));
		var watch = new WindowDragWatch(() => false, () => foreground);
		Assert.False(watch.IsWindowBeingDragged(true, 0));
		foreground = (7, Rect(101, 99));
		Assert.False(watch.IsWindowBeingDragged(true, 60));
	}
}
