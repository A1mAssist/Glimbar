using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TaskbarReorderAnimationTests
{
	private static TaskbarArrangement Layout(params string[] keys)
	{
		return TaskbarLayoutBuilder.ArrangeSlots(keys
			.Select((key, index) => new TaskbarSlot(TaskbarSlotKind.App, 50f, index, key))
			.ToArray());
	}

	[Fact]
	public void NeighboursSpringToTheirNewSlotsWhenTheDraggedIconCrossesThem()
	{
		TaskbarArrangement layout = Layout("a", "b", "c", "d");
		TaskbarOverlayController.PinnedSlotDrag drag = TaskbarOverlayController.PinnedSlotDrag.TryBegin(
			layout, 0, 8f, 0f, slot => slot.Kind == TaskbarSlotKind.App)!;
		Dictionary<int, float> initial = drag.GetOffsets(layout);
		drag.Move(layout, layout.Slots[2].X + 25f, 0f);
		Dictionary<int, float> targets = drag.GetOffsets(layout);

		var animation = new TaskbarReorderAnimation();
		animation.Begin(layout, initial, draggedIndex: 0);
		animation.SetTargets(layout, targets, draggedIndex: 0, snap: false);

		Assert.Equal(layout.Slots[1].X, animation.GetOffsets(layout)![1], precision: 3);
		animation.Advance(1f / 60f, reduceMotion: false);
		float moving = animation.GetOffsets(layout)![1];
		Assert.InRange(moving, layout.Slots[0].X, layout.Slots[1].X);
		Assert.True(moving < layout.Slots[1].X);
		for (int frame = 0; frame < 120; frame++) animation.Advance(1f / 60f, reduceMotion: false);

		Dictionary<int, float> settled = animation.GetOffsets(layout)!;
		Assert.Equal(layout.Slots[0].X, settled[1], precision: 2);
		Assert.Equal(layout.Slots[1].X, settled[2], precision: 2);
	}

	[Fact]
	public void DroppedLayoutTakesOverIconsWithoutJumping()
	{
		TaskbarArrangement layout = Layout("a", "b", "c", "d");
		var initial = new Dictionary<int, float>
		{
			[0] = layout.Slots[0].X, [1] = layout.Slots[1].X,
			[2] = layout.Slots[2].X, [3] = layout.Slots[3].X
		};
		var targets = new Dictionary<int, float>
		{
			[0] = layout.Slots[2].X, [1] = layout.Slots[0].X,
			[2] = layout.Slots[1].X, [3] = layout.Slots[3].X
		};
		var animation = new TaskbarReorderAnimation();
		animation.Begin(layout, initial, draggedIndex: 0);
		animation.SetTargets(layout, targets, draggedIndex: 0, snap: false);
		animation.Advance(0.04f, reduceMotion: false);
		float beforeDrop = animation.GetOffsets(layout)![1];

		TaskbarArrangement reordered = Layout("b", "c", "a", "d");
		animation.WaitForLayout();
		Assert.True(animation.RetargetIfWaiting(reordered, snap: false));
		Dictionary<int, float> afterDrop = animation.GetOffsets(reordered)!;
		Assert.Equal(beforeDrop, afterDrop[0], precision: 3);
		Assert.True(afterDrop[0] > reordered.Slots[0].X);

		for (int frame = 0; frame < 120; frame++) animation.Advance(1f / 60f, reduceMotion: false);
		Dictionary<int, float> settled = animation.GetOffsets(reordered)!;
		Assert.Equal(reordered.Slots[0].X, settled[0], precision: 2);
		Assert.Equal(reordered.Slots[1].X, settled[1], precision: 2);
		Assert.True(animation.ClearIfSettled(activeDrag: false));
		Assert.Null(animation.GetOffsets(reordered));
	}

	[Fact]
	public void CancelledDragReturnsNeighboursSmoothly()
	{
		TaskbarArrangement layout = Layout("a", "b", "c");
		Dictionary<int, float> initial = layout.Slots.Select((slot, index) => (index, slot.X))
			.ToDictionary(pair => pair.index, pair => pair.X);
		var animation = new TaskbarReorderAnimation();
		animation.Begin(layout, initial, draggedIndex: 0);
		animation.SetTargets(layout, new Dictionary<int, float>
		{
			[0] = layout.Slots[0].X, [1] = layout.Slots[0].X, [2] = layout.Slots[1].X
		}, draggedIndex: 0, snap: false);
		animation.Advance(0.04f, reduceMotion: false);
		float beforeCancel = animation.GetOffsets(layout)![1];

		animation.ReturnToLayout(layout, snap: false);

		Assert.Equal(beforeCancel, animation.GetOffsets(layout)![1], precision: 3);
		Assert.True(animation.IsMoving);
		for (int frame = 0; frame < 120; frame++) animation.Advance(1f / 60f, reduceMotion: false);
		Assert.Equal(layout.Slots[1].X, animation.GetOffsets(layout)![1], precision: 2);
	}

	[Fact]
	public void ReducedMotionSnapsNeighboursToTheirTargets()
	{
		TaskbarArrangement layout = Layout("a", "b", "c");
		Dictionary<int, float> initial = layout.Slots.Select((slot, index) => (index, slot.X))
			.ToDictionary(pair => pair.index, pair => pair.X);
		var animation = new TaskbarReorderAnimation();
		animation.Begin(layout, initial, draggedIndex: 0);
		animation.SetTargets(layout, new Dictionary<int, float>
		{
			[0] = layout.Slots[0].X, [1] = layout.Slots[0].X, [2] = layout.Slots[1].X
		}, draggedIndex: 0, snap: true);

		Assert.False(animation.IsMoving);
		Assert.Equal(layout.Slots[0].X, animation.GetOffsets(layout)![1], precision: 3);
		Assert.Equal(layout.Slots[1].X, animation.GetOffsets(layout)![2], precision: 3);
	}
}
