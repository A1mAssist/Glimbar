using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using PinDrag = Glimbar.Shell.Taskbar.TaskbarOverlayController.PinnedSlotDrag;
using Shortcuts = Glimbar.Shell.Taskbar.TaskbarNumberKeyHook.ShortcutHandler;

namespace Glimbar.Tests;

public sealed class TaskbarInputBranchTests
{
	[Theory]
	[InlineData('1', 0)]
	[InlineData('9', 8)]
	[InlineData('0', 9)]
	[InlineData('S', -1)]
	public void AcceptedShortcut_ConsumesRepeatsAndOneRelease(char key, int target)
	{
		var calls = new List<int>();
		var keys = new Shortcuts(slot => { calls.Add(slot); return true; }, () => { calls.Add(-1); return true; },
			vk => vk == 92, () => calls.Add(-2));

		Assert.True(keys.HandleKey(key, true, false));
		Assert.True(keys.HandleKey(key, true, false));
		Assert.True(keys.HandleKey(key, false, true));
		Assert.False(keys.HandleKey(key, false, true));
		Assert.Equal([target, -2], calls);
	}

	[Theory]
	[InlineData('1', 16)]
	[InlineData('1', 17)]
	[InlineData('S', 18)]
	[InlineData('Q', 0)]
	public void ExtraModifiersAndUnrelatedKeys_PassThrough(char key, int modifier)
	{
		var keys = new Shortcuts(_ => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
			vk => vk == 91 || vk == modifier, () => throw new InvalidOperationException());
		Assert.False(keys.HandleKey(key, true, false));
		Assert.False(keys.HandleKey(key, false, true));
	}

	[Fact]
	public void RejectedShortcut_DoesNotCaptureTheKeyOrSuppressWindows()
	{
		bool accept = false;
		int suppressed = 0;
		var keys = new Shortcuts(_ => accept, null, vk => vk == 91, () => suppressed++);
		Assert.False(keys.HandleKey('S', true, false));
		Assert.False(keys.HandleKey('1', true, false));
		Assert.False(keys.HandleKey('1', false, true));
		Assert.Equal(0, suppressed);
		accept = true;
		Assert.True(keys.HandleKey('1', true, false));
		Assert.Equal(1, suppressed);
	}

	[Fact]
	public void ReleasingWindowsDuringRepeat_DropsOnlyTheRepeatingKey()
	{
		bool windowsDown = true;
		var keys = new Shortcuts(_ => true, null, vk => windowsDown && vk == 91, () => { });
		Assert.True(keys.HandleKey('1', true, false));
		Assert.True(keys.HandleKey('2', true, false));
		windowsDown = false;
		Assert.False(keys.HandleKey('1', true, false));
		Assert.False(keys.HandleKey('1', false, true));
		Assert.True(keys.HandleKey('2', false, true));
		Assert.False(keys.HandleKey('2', true, false));
	}

	private static readonly TaskbarArrangement Layout = TaskbarLayoutBuilder.ArrangeSlots([
		new(TaskbarSlotKind.Start, 42), new(TaskbarSlotKind.App, 42, 0, "mail"),
		new(TaskbarSlotKind.Divider, 11), new(TaskbarSlotKind.App, 42, 1, "notes")]);

	private static bool IsPinned(TaskbarSlot slot) => slot.Kind == TaskbarSlotKind.App;

	[Theory]
	[InlineData(7.99f, 7.99f, false)]
	[InlineData(-8, 0, true)]
	[InlineData(8, 0, true)]
	[InlineData(0, 8, true)]
	[InlineData(0, -20, false)]
	public void DragStart_UsesAbsoluteHorizontalAndUpwardVerticalMotion(float dx, float rise, bool starts)
	{
		Assert.Equal(starts, PinDrag.TryBegin(Layout, 1, dx, rise, IsPinned) != null);
	}

	[Fact]
	public void DragStart_RequiresThePressedSlotToRemainPinned()
	{
		Assert.Null(PinDrag.TryBegin(Layout, 1, 8, 0, null));
		Assert.Null(PinDrag.TryBegin(Layout, 0, 8, 0, IsPinned));
		Assert.Null(PinDrag.TryBegin(Layout, Layout.Slots.Count, 8, 0, IsPinned));
		int checks = 0;
		Assert.Null(PinDrag.TryBegin(Layout, 1, 8, 0, slot => IsPinned(slot) && ++checks == 1));
	}

	[Fact]
	public void PullingOff_RestoresOtherSlotsUntilThePointerReturns()
	{
		var drag = PinDrag.TryBegin(Layout, 1, 8, 0, IsPinned)!;
		drag.Move(Layout, 500, 55.99f);
		Assert.False(drag.PullsOff);
		Assert.Equal((0, 1), (drag.SourceRank, drag.TargetRank));
		var offsets = drag.GetOffsets(Layout);
		Assert.Equal(2, offsets.Count);
		Assert.Equal(Layout.Slots[3].X, offsets[1]);
		Assert.Equal(Layout.Slots[1].X, offsets[3]);

		drag.Move(Layout, 500, 56);
		Assert.True(drag.PullsOff);
		Assert.Equal(drag.SourceRank, drag.TargetRank);
		Assert.Equal(Layout.Slots[3].X, drag.GetOffsets(Layout)[3]);
		drag.Move(Layout, Layout.Slots[3].X + 21, 0);
		Assert.False(drag.PullsOff);
		Assert.Equal(1, drag.TargetRank);
	}

	[Fact]
	public void LayoutChange_ClampsTheRankAndCancelsIfThePressedPinDisappears()
	{
		var drag = PinDrag.TryBegin(Layout, 1, 8, 0, IsPinned)!;
		drag.Move(Layout, 500, 0);
		var smaller = TaskbarLayoutBuilder.ArrangeSlots([Layout.Slots[1].Slot]);
		Assert.True(drag.TryRemap(smaller, 0, IsPinned));
		Assert.Equal((0, 0), (drag.SourceRank, drag.TargetRank));
		Assert.Equal(smaller.Slots[0].X, drag.GetOffsets(smaller)[0]);
		Assert.False(drag.TryRemap(smaller, -1, IsPinned));
	}
}
