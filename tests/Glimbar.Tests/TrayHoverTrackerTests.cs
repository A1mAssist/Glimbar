using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TrayHoverTrackerTests
{
	private static readonly SKRectI IconA = new SKRectI(100, 100, 124, 124);
	private static readonly SKRectI IconB = new SKRectI(130, 100, 154, 124);

	[Fact]
	public void EnterThenLeave_ProducesPairedNativeCallbacks()
	{
		var tracker = new TrayHoverTracker();

		TrayHoverTransition enter = tracker.Update("qq", IconA, 112, 112, 1000);
		TrayHoverTransition repeat = tracker.Update("qq", IconA, 112, 112, 1010);
		TrayHoverTransition leave = tracker.Update(null, default, 0, 0, 1400);
		TrayHoverTransition quiet = tracker.Update(null, default, 0, 0, 1410);

		Assert.Equal("qq", enter.EnterId);
		Assert.Equal(IconA, enter.EnterBounds);
		Assert.Equal((112, 112), (enter.EnterX, enter.EnterY));
		Assert.Null(enter.LeaveId);
		Assert.Null(repeat.EnterId);
		Assert.Null(repeat.MoveId);
		Assert.Equal("qq", leave.LeaveId);
		Assert.Equal((112, 112), (leave.LeaveX, leave.LeaveY));
		Assert.Null(leave.EnterId);
		Assert.Null(quiet.LeaveId);
		Assert.Null(tracker.ActiveId);
	}

	[Fact]
	public void SwitchingIcons_LeavesPreviousBeforeEnteringNext()
	{
		var tracker = new TrayHoverTracker();
		tracker.Update("qq", IconA, 112, 112, 1000);

		TrayHoverTransition transition = tracker.Update("wechat", IconB, 142, 112, 1030);

		Assert.Equal("qq", transition.LeaveId);
		Assert.Equal("wechat", transition.EnterId);
		Assert.Equal(IconB, transition.EnterBounds);
	}

	[Fact]
	public void MovingInsideIcon_IsThrottledAndKeepsLatestCoordinates()
	{
		var tracker = new TrayHoverTracker();
		tracker.Update("qq", IconA, 105, 110, 1000);

		TrayHoverTransition early = tracker.Update("qq", IconA, 106, 111, 1020);
		TrayHoverTransition later = tracker.Update("qq", IconA, 110, 115, 1060);
		TrayHoverTransition unchanged = tracker.Update("qq", IconA, 110, 115, 1200);

		Assert.Null(early.MoveId);
		Assert.Equal("qq", later.MoveId);
		Assert.Equal((110, 115), (later.MoveX, later.MoveY));
		Assert.Null(unchanged.MoveId);
	}

	[Fact]
	public void BlankIconId_IsTreatedAsLeave()
	{
		var tracker = new TrayHoverTracker();
		tracker.Update("qq", IconA, 112, 112, 1000);

		TrayHoverTransition transition = tracker.Update("  ", IconA, 112, 112, 1100);

		Assert.Equal("qq", transition.LeaveId);
		Assert.Null(transition.EnterId);
		Assert.Null(tracker.ActiveId);
	}

	[Fact]
	public void Reset_LeavesActiveIconOnlyOnce()
	{
		var tracker = new TrayHoverTracker();
		tracker.Update("qq", IconA, 112, 112, 1000);

		Assert.Equal("qq", tracker.Reset().LeaveId);
		Assert.Null(tracker.Reset().LeaveId);
	}
}
