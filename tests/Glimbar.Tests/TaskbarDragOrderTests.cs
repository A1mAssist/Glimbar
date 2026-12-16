using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Taskbar;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarDragOrderTests
{
	[Fact]
	public void AppOrder_MovesUnpinnedAppWithoutChangingPinStateOrDroppingAbsentApps()
	{
		var pins = new[]
		{
			new PinnedApp("notes", "Notes", ""),
			new PinnedApp("mail", "Mail", "")
		};
		var stored = new[] { "notes", "absent" };
		var current = new[] { "notes", "browser", "mail" };
		var order = TaskbarIconOrder.MoveBefore(stored, current, "browser", "mail");
		Assert.Equal(["notes", "absent", "browser", "mail"], order);
		var orderedPins = TaskbarSlotSorter.OrderByKeySequence(pins, pin => pin.AppKey, order);
		Assert.Equal(["notes", "mail"], orderedPins.Select(pin => pin.AppKey));
		Assert.Equal(TaskbarSlotSorter.MoveItem(order, 2, 3), TaskbarIconOrder.MoveBefore(order, current, "browser", null));
	}

	[Fact]
	public void TrayOrder_KeepsPinnedVisibilityAndPersistsHiddenPosition()
	{
		var a = new TrayIconState("callback-a", "A", null, true) { PreferenceKey = "app:a" };
		var b = new TrayIconState("callback-b", "B", null, true) { PreferenceKey = "app:b" };
		var c = new TrayIconState("callback-c", "C", null, false) { PreferenceKey = "app:c" };
		var arranged = IslandController.ArrangeTrayIcons([a, b, c], false, ["app:c", "app:a"], new Dictionary<string, bool> { ["app:b"] = false });
		Assert.Equal(["app:c", "app:a", "app:b"], arranged.Select(icon => icon.PreferenceKey));
		Assert.Equal([false, true, false], arranged.Select(icon => icon.Shown));
		var order = TaskbarIconOrder.MoveBefore(["app:c", "app:a"], arranged.Select(icon => icon.PreferenceKey).ToArray(), "app:a", "app:c");
		var reordered = IslandController.ArrangeTrayIcons([a, b, c], false, order, new Dictionary<string, bool> { ["app:b"] = false });
		Assert.Equal(["app:a", "app:c", "app:b"], reordered.Select(icon => icon.PreferenceKey));
		Assert.Equal([true, false, false], reordered.Select(icon => icon.Shown));
	}

	[Fact]
	public void TrayDrop_UsesCentersOfRemainingIconsAndCanInsertAtEnd()
	{
		var arrangement = TaskbarLayoutBuilder.ArrangeSlots([
			new(TaskbarSlotKind.TrayMore, 24), new(TaskbarSlotKind.Tray, 28, 0, "a"),
			new(TaskbarSlotKind.Tray, 28, 1, "b"), new(TaskbarSlotKind.Tray, 28, 2, "c")]);
		var remaining = arrangement.Slots.Skip(1).Take(2).ToList();
		TaskbarOverlayController.GetTrayDropRank(remaining, arrangement.Slots[1].X, out int beforeFirst);
		TaskbarOverlayController.GetTrayDropRank(remaining, arrangement.Slots[1].X + 14, out int afterFirst);
		TaskbarOverlayController.GetTrayDropRank(remaining, arrangement.Slots[2].X + 28, out int end);
		Assert.Equal((0, 1, 2), (beforeFirst, afterFirst, end));
	}
}
