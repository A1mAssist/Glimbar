using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Tray;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;
using Mode = Glimbar.Platform.Interop.TaskbarGuard.TaskbarAutoHideMode;

namespace Glimbar.Rendering.Tests;

public sealed class MenuBarTrayTests
{
	private static readonly SKRectI Strip = new(-1920, -60, 0, 0);
	private static readonly SKRectI More = new(-450, -60, -412, 0);
	private static readonly (string Id, SKRectI Bounds)[] Visible =
		[("chat", new(-412, -60, -370, 0)), ("mail", new(-370, -60, -328, 0))];

	[Fact]
	public void SmartModeWaitsForTheMenuAndKeepsWindowsReachable()
	{
		var menu = new AppSettings { MacMenuBar = true };
		Mode Resolve(AppSettings settings, bool ready = true, bool dock = false, bool side = false) =>
			TrayCoordinator.WindowsTaskbarMode(settings, dock, ready, side);

		Assert.Equal(Mode.Normal, Resolve(menu, ready: false));
		Assert.Equal(Mode.AutoHide, Resolve(menu));
		Assert.Equal(Mode.Normal, Resolve(menu with { MacMenuBar = false }));
		Assert.Equal(Mode.Normal, Resolve(menu with { MenuBarCoexistence = "custom" }));
		var compact = menu with { MenuBarCoexistence = "compact" };
		Assert.Equal(Mode.Normal, Resolve(compact));
		Assert.Equal(Mode.AutoHide, Resolve(compact with { AutoHideTaskbarOnSide = true }, side: true));
		Assert.Equal(Mode.Hidden, Resolve(compact with { HideTaskbar = true }));
		Assert.Equal(Mode.Hidden, Resolve(compact with { CustomTaskbar = true }, dock: true));
		Assert.Equal(Mode.Normal, Resolve(menu with { CustomTaskbar = true }, ready: false));
	}

	[Fact]
	public void OverflowUsesRenderedIdsIncludingSpaceConstrainedIconsInUserOrder()
	{
		TrayIconState[] tray = [new("chat", "Chat", null, true), new("music", "Music", null, false),
			new("mail", "Mail", null, true), new("extra", "Extra", null, true)];
		var icons = TaskbarFlyoutCoordinator.MenuBarOverflow(tray, Visible).ToList();
		Assert.Equal([tray[1], tray[3]], icons);
		Assert.Equal(tray, TaskbarFlyoutCoordinator.MenuBarOverflow(tray, []));
		var published = TrayCoordinator.TrayPlacementsWithOverflow(tray, Visible, More);
		Assert.Equal([Visible[0], Visible[1], ("music", More), ("extra", More)], published);
		Assert.Same(Visible, TrayCoordinator.TrayPlacementsWithOverflow([tray[0], tray[2]], Visible, More));
		Assert.Null(TrayCoordinator.HitTrayIcon(Visible, new PixelPoint { X = More.MidX, Y = More.MidY }));
	}

	[Fact]
	public void LimitFoldsWithoutErasingPinsAndMakesRoomAtTheEndForANewPin()
	{
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(),
			[new("chat", "Chat", null), new("mail", "Mail", null), new("music", "Music", null)], null, []);
		var settings = new AppSettings { MacMenuBar = true, MenuBarTrayLimit = 2 };
		var scene = TaskbarSurfaceHost.CreateScene(data, settings, DateTime.Now);
		using var renderer = new TaskbarOverlayRenderer { MenuSettings = settings };
		MenuBarLayout Layout() => renderer.BuildMenuBar(scene, 1440, 46, default);
		string[] Pins(MenuBarLayout bar) => [.. bar.Items.Where(i => i.Slot.Kind == TaskbarSlotKind.Tray).Select(i => i.Slot.Key)];
		var limited = Layout();
		Assert.Equal(["chat", "mail"], Pins(limited));
		Assert.All(scene.Tray, icon => Assert.True(icon.Shown));
		Assert.Single(limited.Items, i => i.Slot.Kind == TaskbarSlotKind.TrayMore);
		Assert.Equal("music", limited.FirstFolded);
		TaskbarTrayDrop End(string id, bool fromFlyout) => TaskbarLayoutCoordinator.MenuBarTrayDrop(Strip, More, Visible,
			id, new PixelPoint { X = -330, Y = -30 }, fromFlyout, limited.TrayCapacity, limited.FirstFolded);
		Assert.Equal("music", End("chat", false).BeforeKey);
		var insert = End("music", true);
		var order = TaskbarIconOrder.MoveBefore([], Pins(limited).Append("music").ToArray(), "music", insert.BeforeKey);
		scene.Tray = TaskbarLayoutCoordinator.ArrangeTrayIcons(scene.Tray, true, order, settings.TaskbarTrayVisibility);
		Assert.Equal(["chat", "music"], Pins(Layout()));

		renderer.MenuSettings = settings with { MenuBarTrayLimit = 0 };
		var folded = Layout();
		Assert.Empty(Pins(folded));
		Assert.Single(folded.Items, i => i.Slot.Kind == TaskbarSlotKind.TrayMore);
		Assert.Equal(TaskbarTrayDrop.None, TaskbarLayoutCoordinator.MenuBarTrayDrop(Strip, More, [], "music",
			new PixelPoint { X = More.MidX, Y = More.MidY }, true, folded.TrayCapacity));
		renderer.MenuSettings = settings with { MenuBarTrayLimit = -1 };
		Assert.Equal(["chat", "music", "mail"], Pins(Layout()));
		Assert.DoesNotContain(Layout().Items, i => i.Slot.Kind == TaskbarSlotKind.TrayMore);
	}

	[Fact]
	public void TopFlyoutOpensBelowTheStripAndAnimatesFromTheArrowEvenAtTheScreenEdge()
	{
		var screen = new NativeRect { Left = -1920, Top = -60, Right = 0, Bottom = 1020 };
		var bar = (Strip.Left, Strip.Top, Strip.Right, Strip.Bottom);
		var center = new PixelPoint { X = More.MidX, Y = More.MidY };
		var popup = PopupPlacementLogic.PlaceFlyout(screen, bar, center, 300, 160, 12);
		Assert.Equal((center.X - 150, 12), (popup.Rect.Left, popup.Rect.Top));
		Assert.Equal((.5, 0d), (popup.Origin.X, popup.Origin.Y));
		center.X = -60;
		popup = PopupPlacementLogic.PlaceFlyout(screen, bar, center, 300, 160, 12);
		Assert.Equal((-300, 12), (popup.Rect.Left, popup.Rect.Top));
		Assert.Equal((.8, 0d), (popup.Origin.X, popup.Origin.Y));
		var brand = PopupPlacementLogic.PlaceTrayMenu(screen, -1900, -30, 250, 260, 12, false, bar);
		Assert.Equal((-1900, 12), (brand.Rect.Left, brand.Rect.Top));
	}

	[Fact]
	public void HoverAndLeaveKeepPhysicalSlotAndCursorAcrossAnAdjacentIcon()
	{
		var tracker = new TrayHoverTracker();
		TrayHoverTransition Move(int x, int y, long tick)
		{
			var hit = TrayCoordinator.HitTrayIcon(Visible, new PixelPoint { X = x, Y = y });
			return tracker.Update(hit?.Id, hit?.Bounds ?? default, x, y, tick);
		}
		var enter = Move(-371, -32, 100);
		Assert.Equal(Visible[0], (enter.EnterId, enter.EnterBounds));
		Assert.Null(Move(-371, -32, 200).MoveId);
		var next = Move(-370, -31, 250);
		Assert.Equal(Visible[0], (next.LeaveId, next.LeaveBounds));
		Assert.Equal((-371, -32), (next.LeaveX, next.LeaveY));
		Assert.Equal(Visible[1], (next.EnterId, next.EnterBounds));
		var leave = Move(-370, 0, 300);
		Assert.Equal(Visible[1], (leave.LeaveId, leave.LeaveBounds));
	}

	[Fact]
	public void ReorderAndFoldUseTheSameTargetsAsDragFromOverflow()
	{
		TaskbarTrayDrop Drop(string id, int x, int y = -30) => TaskbarLayoutCoordinator.MenuBarTrayDrop(
			Strip, More, Visible, id, new PixelPoint { X = x, Y = y });
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Bar, "chat"), Drop("mail", -400));
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Bar), Drop("chat", -332));
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Hidden), Drop("chat", -430));
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Bar, "mail"), Drop("music", -366));
		Assert.Equal(TaskbarTrayDrop.None, Drop("chat", -900));
		Assert.Equal(TaskbarTrayDrop.None, Drop("chat", -430, 1));
		// A temporary arrow can displace the very icon being dragged on a narrow bar.
		var arrow = new PixelPoint { X = More.MidX, Y = More.MidY };
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Hidden), TaskbarLayoutCoordinator.MenuBarTrayDrop(
			Strip, More, [], "music", arrow));
		Assert.Equal(new TaskbarTrayDrop(TaskbarTrayDropZone.Bar), TaskbarLayoutCoordinator.MenuBarTrayDrop(
			Strip, More, [], "music", arrow, fromFlyout: true));
	}
}
