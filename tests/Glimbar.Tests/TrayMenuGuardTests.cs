using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TrayMenuGuardTests
{
	private const uint OwnPid = 42;
	private const uint AppPid = 500;
	private const uint HelperPid = 600;
	private const uint OtherPid = 900;
	private static readonly TrayWindowInfo Overlay = Plain(1, OwnPid, "Glimbar.Overlay");
	private static readonly TrayWindowInfo AppMain = Plain(100, AppPid, "MainWindow");
	private static readonly TrayWindowInfo OtherWindow = Plain(400, OtherPid, "OtherMain");

	[Fact]
	public void NewSystemMenuOfClickedApp_KeepsPanelOpenWhileTheAppHoldsForeground()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm((int)AppPid);
		var systemMenu = new TrayWindowInfo(200, AppPid, "#32768", 0x94800000L, 0x189L, false);
		state.Current = Snapshot(200, AppPid, true, Overlay, AppMain, systemMenu);

		Assert.True(state.Guard.Poll());
		Assert.True(state.Guard.HasPopup);

		state.Current = Snapshot(1, OwnPid, true, Overlay, AppMain);
		Assert.False(state.Guard.Poll());
		Assert.False(state.Guard.HasPopup);
	}

	[Fact]
	public void WinFormsStylePopup_DoesNotNeedToBeOwnedOrSystemClass()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm((int)AppPid);
		var winFormsMenu = new TrayWindowInfo(201, AppPid, "WindowsForms10.Window.20808.app", 0x96000000L, 0x10008L, false);
		state.Current = Snapshot(201, AppPid, true, Overlay, AppMain, winFormsMenu);

		Assert.True(state.Guard.Poll());
	}

	[Fact]
	public void HiddenOwnerWindow_TakingForeground_KeepsPanelOpen()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm((int)AppPid);
		// TrackPopupMenu apps frequently call SetForegroundWindow on their hidden
		// notification window before the menu window becomes visible.
		state.Current = Snapshot(300, AppPid, false, Overlay, AppMain);

		Assert.True(state.Guard.Poll());

		state.Current = Snapshot(1, OwnPid, true, Overlay, AppMain);
		Assert.False(state.Guard.Poll());
	}

	[Fact]
	public void HelperProcessMenu_KeepsPanelOpenWithHiddenOwnerInForeground()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain, OtherWindow));
		state.Guard.Arm((int)AppPid);
		var helperMenu = new TrayWindowInfo(220, HelperPid, "Qt5QWindowPopup", 0x96000000L, 0x80008L, false);
		state.Current = Snapshot(700, HelperPid, false, Overlay, AppMain, OtherWindow, helperMenu);

		Assert.True(state.Guard.Poll());

		state.Current = Snapshot(400, OtherPid, true, Overlay, AppMain, OtherWindow);
		Assert.False(state.Guard.Poll());
	}

	[Fact]
	public void ExistingVisibleAppWindow_BringsForwardOnlyWithShortGrace_ThenPopupMustAppear()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm((int)AppPid);
		state.Current = Snapshot(100, AppPid, true, Overlay, AppMain);

		state.Now = 100;
		Assert.True(state.Guard.Poll());

		state.Now = 700;
		Assert.False(state.Guard.Poll());

		// If the menu materialises late, the real popup keeps the panel open past the grace.
		var systemMenu = new TrayWindowInfo(200, AppPid, "#32768", 0x94800000L, 0x189L, false);
		state.Current = Snapshot(200, AppPid, true, Overlay, AppMain, systemMenu);
		Assert.True(state.Guard.Poll());
	}

	[Fact]
	public void UnrelatedAppNewWindow_DoesNotKeepPanelOpen()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm((int)AppPid);
		var otherNewWindow = Plain(800, OtherPid, "Notepad");
		state.Current = Snapshot(800, OtherPid, true, Overlay, AppMain, otherNewWindow);

		Assert.False(state.Guard.Poll());

		// Even an unrelated topmost popup that appears long after the click is not
		// mistaken for a response to the tray icon click.
		var startMenu = new TrayWindowInfo(900, OtherPid, "Windows.UI.Core.CoreWindow", 0x96000000L, 0x10008L, false);
		state.Current = Snapshot(900, OtherPid, true, Overlay, AppMain, startMenu);
		state.Now = 5000;
		Assert.False(state.Guard.Poll());
	}

	[Fact]
	public void LeftClickDisarmOrZeroProcess_StopsGuard()
	{
		var state = new GuardState(Snapshot(1, OwnPid, true, Overlay, AppMain));
		state.Guard.Arm(0);
		state.Current = Snapshot(200, AppPid, true, Overlay, AppMain,
			new TrayWindowInfo(200, AppPid, "#32768", 0x94800000L, 0x189L, false));
		Assert.False(state.Guard.Poll());

		state.Guard.Arm((int)AppPid);
		Assert.True(state.Guard.Poll());
		state.Guard.Reset();
		Assert.False(state.Guard.Poll());
		Assert.False(state.Guard.HasPopup);
	}

	[Fact]
	public void OverflowIconClick_UsesClickedIconProcessNotOverflowSlot()
	{
		TaskbarScene? Scene(params TrayIconState[] tray) => new TaskbarScene(
			[], new Dictionary<string, SKImage>(), tray, default, TaskbarExtras.Empty, default, _ => false);

		var opened = Scene(
			new TrayIconState("qq", "QQ", null, false, 1111),
			new TrayIconState("steam", "Steam", null, false, 2222));
		var current = Scene(
			new TrayIconState("qq", "QQ", null, false, 1111),
			new TrayIconState("steam", "Steam", null, false, 2222));

		Assert.Equal(2222, IslandController.FindTrayIconProcessId(current, opened, "steam"));
		Assert.Equal(1111, IslandController.FindTrayIconProcessId(null, opened, "qq"));
		Assert.Equal(0, IslandController.FindTrayIconProcessId(current, opened, "missing"));
	}

	private sealed class GuardState
	{
		public TrayMenuGuard Guard { get; }
		public TrayDesktopSnapshot Current { get; set; }
		public long Now { get; set; }

		public GuardState(TrayDesktopSnapshot initial)
		{
			Current = initial;
			Guard = new TrayMenuGuard(() => Current, () => Now, OwnPid);
		}
	}

	private static TrayDesktopSnapshot Snapshot(nint foreground, uint foregroundPid, bool foregroundVisible, params TrayWindowInfo[] windows) =>
		new(foreground, foregroundPid, foregroundVisible, windows);

	private static TrayWindowInfo Plain(nint handle, uint processId, string className) =>
		new(handle, processId, className, 0x00CF0000L, 0L, false);
}
