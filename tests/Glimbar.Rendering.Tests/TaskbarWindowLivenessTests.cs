using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarWindowLivenessTests
{
	[Fact]
	public void MissingWindowHandleOrWindowIsStale()
	{
		Assert.True(TaskbarShellHost.IsStaleTaskWindow(0, 42, false, 0));
		Assert.True(TaskbarShellHost.IsStaleTaskWindow(100, 42, false, 42));
	}

	[Fact]
	public void LiveWindowWithUnknownProcessIsKept()
	{
		Assert.False(TaskbarShellHost.IsStaleTaskWindow(100, null, true, 42));
		Assert.False(TaskbarShellHost.IsStaleTaskWindow(100, 0, true, 42));
	}

	[Fact]
	public void ReusedWindowHandleWithNewProcessIsStale()
	{
		Assert.False(TaskbarShellHost.IsStaleTaskWindow(100, 42, true, 42));
		Assert.True(TaskbarShellHost.IsStaleTaskWindow(100, 42, true, 43));
		Assert.True(TaskbarShellHost.IsStaleTaskWindow(100, 42, true, 0));
	}
}
