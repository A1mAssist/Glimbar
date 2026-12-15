using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Tests;

public sealed class TaskbarProgressTests
{
	[Theory]
	[InlineData(TaskProgressVisibility.AllScreens, false, false, true)]
	[InlineData(TaskProgressVisibility.PrimaryOrOwnScreen, true, false, true)]
	[InlineData(TaskProgressVisibility.PrimaryOrOwnScreen, false, true, true)]
	[InlineData(TaskProgressVisibility.PrimaryOrOwnScreen, false, false, false)]
	[InlineData(TaskProgressVisibility.OwnScreenOnly, true, false, false)]
	[InlineData(TaskProgressVisibility.OwnScreenOnly, false, true, true)]
	[InlineData(-1, false, false, true)]
	public void VisibilityDependsOnPrimaryAndOwnerIndependently(int mode, bool primary, bool owner, bool visible) =>
		Assert.Equal(visible, TaskProgressVisibility.ShouldShowOnScreen(mode, primary, owner));

	[Theory]
	[InlineData(0, 0, TaskProgressKind.None, 0)]
	[InlineData(0, 32767, TaskProgressKind.Running, 0.5f)]
	[InlineData(1, 32767, TaskProgressKind.Busy, 0)]
	[InlineData(3, -10, TaskProgressKind.Running, 0)]
	[InlineData(11, 65535, TaskProgressKind.Paused, 1)]
	[InlineData(15, 10000, TaskProgressKind.Failed, 0.15f)]
	public void ShellFlagsUsePriorityAndRoundToWholePercent(int flags, int value, TaskProgressKind kind, float fraction) =>
		Assert.Equal(new TaskProgress(kind, fraction), TaskProgress.FromShellProgress(flags, value));

	[Fact]
	public void GroupShowsLeastProgressWithinMostSevereState()
	{
		static TaskWindow Window(int id, TaskProgressKind kind, float fraction) =>
			new(id, "mail", "Inbox", false, false, false, new TaskProgress(kind, fraction));

		var group = TaskProgress.AggregateWindowProgress([
			Window(1, TaskProgressKind.Running, 0.1f),
			Window(2, TaskProgressKind.Paused, 0.8f),
			Window(3, TaskProgressKind.Paused, 0.5f)]);
		Assert.Equal(new TaskProgress(TaskProgressKind.Paused, 0.5f), group);
		Assert.Equal(TaskProgress.None, TaskProgress.AggregateWindowProgress([]));
	}
}
