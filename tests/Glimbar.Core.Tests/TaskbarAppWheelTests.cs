using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarAppWheelTests
{
	[Theory]
	[InlineData(false, false, false, 1, 0, 0)]
	[InlineData(false, true, false, 0, 0, -1)]
	[InlineData(true, false, false, 1, 1, 0)]
	[InlineData(true, true, false, 1, 1, 0)]
	[InlineData(true, true, true, 1, 0, -1)]
	[InlineData(true, true, false, 0, 0, 0)]
	[InlineData(true, true, true, 0, 0, -1)]
	public void RoutesOneGestureToOnlyOneAction(bool volume, bool windows, bool shift, int id, int level, int cycle)
	{
		Assert.Equal((level, cycle), new TaskbarAppWheel().Consume("a", id, 120, volume, windows, shift));
	}

	[Fact]
	public void PartialNotchesStayWithTheirOriginalSessionAndMode()
	{
		var wheel = new TaskbarAppWheel();
		Assert.Equal((0, 0), wheel.Consume("a", 1, 80, true, true, false));
		Assert.Equal((0, 0), wheel.Consume("b", 2, 80, true, true, false));
		Assert.Equal((0, 0), wheel.Consume("b", 3, 80, true, true, false));
		Assert.Equal((0, 0), wheel.Consume("b", 3, 80, true, true, true));
		Assert.Equal((0, -2), wheel.Consume("b", 3, 160, true, true, true));
		Assert.Equal((-1, 0), wheel.Consume("b", 3, -120, true, true, false));
	}

	[Fact]
	public void CyclesInEitherDirectionButNeverLaunchesOrMinimizesSingleWindows()
	{
		TaskWindow[] windows = [new(7, "a", "", false, false, false), new(8, "a", "", false, true, false), new(9, "a", "", false, false, false)];
		Assert.Equal(0, TaskbarAppWheel.WindowTarget([], -1, 1));
		Assert.Equal(0, TaskbarAppWheel.WindowTarget(windows[..1], 0, -1));
		Assert.Equal(7, TaskbarAppWheel.WindowTarget(windows, 2, 1));
		Assert.Equal(9, TaskbarAppWheel.WindowTarget(windows, 0, -1));
		Assert.Equal(7, TaskbarAppWheel.WindowTarget(windows, -1, 1));
		Assert.Equal(9, TaskbarAppWheel.WindowTarget(windows, -1, -1));
		Assert.Equal(8, TaskbarAppWheel.WindowTarget(windows, 2, 2));
	}
}
