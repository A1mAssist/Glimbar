using System.Collections.Generic;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Tests;

public sealed class TrayPopupWatcherTests
{
	[Fact]
	public void NewVisibleProcessWindow_IsDetectedAsAppPopup()
	{
		var visible = new HashSet<nint> { 10, 20 };
		var watcher = new TrayPopupWatcher(1234, _ => new HashSet<nint>(visible));

		Assert.False(watcher.Poll());

		visible.Add(99);
		Assert.True(watcher.Poll());
		Assert.True(watcher.HasPopup);

		visible.Remove(99);
		Assert.False(watcher.Poll());
		Assert.False(watcher.HasPopup);
	}

	[Fact]
	public void ExistingWindowsAndMissingProcess_AreNotPopups()
	{
		Assert.False(new TrayPopupWatcher(0, _ => new HashSet<nint> { 1 }).Poll());
		Assert.False(new TrayPopupWatcher(55, _ => new HashSet<nint> { 1, 2 }).Poll());
	}
}
