using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarIconSourceTests
{
	private static readonly Glimbar.Core.Taskbar.Model.PinnedApp ExplorerPin =
		new("microsoft.windows.explorer", @"shell:AppsFolder\Microsoft.Windows.Explorer", "File Explorer");

	[Fact]
	public void PinnedAppUsesItsPinnedIconInsteadOfWindowPublishedIcon()
	{
		Assert.False(TaskbarShellHost.CanUseWindowPublishedIcon(@"C:\Windows\explorer.exe", ExplorerPin));
	}

	[Fact]
	public void UnpinnedWindowCanUseItsWindowPublishedIcon()
	{
		Assert.True(TaskbarShellHost.CanUseWindowPublishedIcon(@"C:\Program Files\WinRAR\WinRAR.exe", null));
	}

	[Fact]
	public void ShellEntryKeepsItsShellIcon()
	{
		Assert.False(TaskbarShellHost.CanUseWindowPublishedIcon(@"shell:AppsFolder\Example.App_123!App", null));
	}

	[Fact]
	public void PinnedLookupMatchesAppKeyIgnoringCase()
	{
		Assert.Same(ExplorerPin, TaskbarShellHost.FindPinnedApp([ExplorerPin], "Microsoft.Windows.Explorer"));
	}
}
