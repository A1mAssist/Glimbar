using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarDesktopToggleTests
{
	private const long ToolWindow = 0x80L;

	private const long AppWindow = 0x40000L;

	private const long NoActivate = 0x08000000L;

	[Fact]
	public void VisibleNormalWindowIsAToggleTarget()
	{
		Assert.True(TaskbarDesktopMinimizer.IsToggleTarget(visible: true, minimized: false, cloaked: false, hasOwner: false, extendedStyle: 0));
	}

	[Fact]
	public void HiddenMinimizedOrCloakedWindowIsSkipped()
	{
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(visible: false, minimized: false, cloaked: false, hasOwner: false, extendedStyle: 0));
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(visible: true, minimized: true, cloaked: false, hasOwner: false, extendedStyle: 0));
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(visible: true, minimized: false, cloaked: true, hasOwner: false, extendedStyle: 0));
	}

	[Fact]
	public void ToolOwnedOrNoActivateWindowsAreSkippedUnlessMarkedAsApps()
	{
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: true, extendedStyle: 0));
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: false, extendedStyle: ToolWindow));
		Assert.False(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: false, extendedStyle: NoActivate));
		Assert.True(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: true, extendedStyle: AppWindow));
		Assert.True(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: false, extendedStyle: ToolWindow | AppWindow));
		Assert.True(TaskbarDesktopMinimizer.IsToggleTarget(true, false, false, hasOwner: false, extendedStyle: NoActivate | AppWindow));
	}

	[Fact]
	public void WinDTogglesDesktopOncePerKeyPressAndSuppressesTheChord()
	{
		int toggles = 0;
		int suppressions = 0;
		var handler = new TaskbarNumberKeyHook.ShortcutHandler(
			activateSlot: _ => false,
			openSearch: null,
			isPressed: key => key == 91,
			suppressWindowsKey: () => suppressions++,
			toggleDesktop: () => { toggles++; return true; });

		Assert.True(handler.HandleKey(68, isKeyDown: true, isKeyUp: false));
		Assert.True(handler.HandleKey(68, isKeyDown: true, isKeyUp: false));
		Assert.Equal(1, toggles);
		Assert.Equal(1, suppressions);

		Assert.True(handler.HandleKey(68, isKeyDown: false, isKeyUp: true));
		Assert.True(handler.HandleKey(68, isKeyDown: true, isKeyUp: false));
		Assert.Equal(2, toggles);
	}

	[Fact]
	public void ModifiedWinDIsNotHandledAShowDesktopShortcut()
	{
		int toggles = 0;
		var handler = new TaskbarNumberKeyHook.ShortcutHandler(
			activateSlot: _ => false,
			openSearch: null,
			isPressed: key => key == 91 || key == 17,
			suppressWindowsKey: () => { },
			toggleDesktop: () => { toggles++; return true; });

		Assert.False(handler.HandleKey(68, isKeyDown: true, isKeyUp: false));
		Assert.Equal(0, toggles);
	}

	[Fact]
	public void InjectedShortcutsAreLeftForWindows()
	{
		Assert.False(TaskbarNumberKeyHook.IsInjectedInput(0, 0));
		Assert.True(TaskbarNumberKeyHook.IsInjectedInput(0, 0x10));
		Assert.True(TaskbarNumberKeyHook.IsInjectedInput(0, 0x02));
		Assert.True(TaskbarNumberKeyHook.IsInjectedInput(1313886286, 0));
	}
}
