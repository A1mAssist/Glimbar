using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using StartLaunch = Glimbar.App.IslandController.StartLaunch;

namespace Glimbar.Tests;

public sealed class IslandStartLaunchTests
{
	private static StartLaunch Pending() => new(monitor: 7, known: [1, 2], frontBefore: 1, openedAt: 10);
	private static TaskWindow Window(nint handle) => new(handle, "app", "Title", false, false, false);

	[Fact]
	public void WaitingForStart_ExpiresOnlyAfterThreeSecondsWithoutSeeingStart()
	{
		var pending = Pending();
		Assert.Same(pending, pending.ObserveForeground(13, false, _ => false));
		Assert.Null(pending.ObserveForeground(13.001, false, _ => true));
		var shown = pending.ObserveForeground(13.001, true, _ => false);
		Assert.NotNull(shown);
		Assert.True(shown.Shown);
		Assert.False(pending.Shown);
		Assert.Same(shown, shown.ObserveForeground(14, true, _ => false));
	}

	[Fact]
	public void ClosingStart_ChecksTheMonitorOnceAndReopeningStartsANewCloseInterval()
	{
		var shown = Pending() with { Shown = true };
		Assert.Null(shown.ObserveForeground(14, false, monitor => monitor != 7));
		var closed = shown.ObserveForeground(14, false, monitor => monitor == 7);
		Assert.NotNull(closed);
		Assert.Equal(14, closed.ClosedAt);
		Assert.Same(closed, closed.ObserveForeground(15, false, _ => false));
		Assert.False(closed.HasExpired(24));
		Assert.True(closed.HasExpired(24.001));

		var reopened = closed.ObserveForeground(24.001, true, _ => false);
		Assert.NotNull(reopened);
		Assert.Null(reopened.ClosedAt);
		Assert.Equal(10, reopened.OpenedAt);
		Assert.False(reopened.HasExpired(130));
		Assert.True(reopened.HasExpired(130.001));
	}

	[Fact]
	public void FirstUnknownWindow_WinsOverAnExistingForegroundWindowEvenBeforeStartCloses()
	{
		var shown = Pending() with { Shown = true };
		var closed = shown with { ClosedAt = 15 };
		TaskWindow[] windows = [Window(2), Window(9), Window(3)];
		Assert.Same(windows[1], shown.SelectWindow(windows, 2, 14, false, _ => false));
		Assert.Same(windows[1], closed.SelectWindow(windows, 2, 15, true, _ => throw new InvalidOperationException()));
	}

	[Theory]
	[InlineData(null, 2, true, true, false)]
	[InlineData(15.0, 2, true, true, true)]
	[InlineData(13.501, 2, true, true, true)]
	[InlineData(13.5, 2, true, true, false)]
	[InlineData(14.0, 1, true, true, false)]
	[InlineData(14.0, 2, false, true, false)]
	[InlineData(14.0, 2, true, false, false)]
	[InlineData(14.0, 3, true, true, false)]
	public void ExistingWindow_RequiresRecentCloseNewForegroundAndSameMonitor(
		double? closedAt, int foreground, bool appsOnOwnScreen, bool sameMonitor, bool selected)
	{
		var launch = Pending() with { Shown = true, ClosedAt = closedAt };
		TaskWindow[] windows = [Window(1), Window(2)];
		var target = launch.SelectWindow(windows, foreground, 15, appsOnOwnScreen, monitor => sameMonitor && monitor == 7);
		Assert.Same(selected ? windows[1] : null, target);
	}

	[Fact]
	public void PinFromStart_KeepsTheOriginalListForDuplicatePathsAndAppendsNewPathsInOrder()
	{
		TaskbarPin[] pins = [new(@"C:\Apps\Mail.exe", "Mail", "mail")];
		Assert.Same(pins, IslandController.PinFromStart(pins, @"c:\apps\MAIL.EXE", "Other"));
		var updated = IslandController.PinFromStart(pins, "notes.exe", "Notes");
		Assert.Single(pins);
		Assert.Equal([pins[0], new TaskbarPin("notes.exe", "Notes", "")], updated);
	}
}
