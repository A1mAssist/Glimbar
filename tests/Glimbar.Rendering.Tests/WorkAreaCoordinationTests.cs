using System.Reflection;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class WorkAreaCoordinationTests
{
	[Theory]
	[InlineData(0, 0, 1920, 984, true)]
	[InlineData(0, 54, 1920, 984, true)]
	[InlineData(40, 54, 1880, 984, true)]
	[InlineData(0, 54, 1920, 1000, false)]
	public void StartOnlyRestoresItsOwnBottomEdge(int left, int top, int right, int bottom, bool restore)
	{
		var original = new NativeRect { Right = 1920, Bottom = 1080 };
		var temporary = original;
		temporary.Bottom = 984;
		var current = new NativeRect { Left = left, Top = top, Right = right, Bottom = bottom };
		Assert.Equal(restore, TaskbarWorkAreaBroker.TryRestoreBottom(current, temporary, original, out var restored));
		Assert.Equal((left, top, right, restore ? 1080 : bottom),
			(restored.Left, restored.Top, restored.Right, restored.Bottom));
	}

	[Fact]
	public void LatePositionCallbackCannotReclaimAReleasedBar()
	{
		using var bar = new TaskbarOverlayController();
		bar.ReleaseAppBar();
		var callback = typeof(TaskbarOverlayController).GetMethod("HandleAppBarMessage", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(callback);
		// Without the guard this attempts to reserve an uninitialized AppBar and throws.
		callback.Invoke(bar, [1, (nint)0]);
	}
}
