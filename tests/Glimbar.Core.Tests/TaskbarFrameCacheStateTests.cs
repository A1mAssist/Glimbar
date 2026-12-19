using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarFrameCacheStateTests
{
	private static TaskbarFrameCacheConditions Neutral => new(
		IsVertical: false,
		SlotAnimating: false,
		TrayChevronAnimating: false,
		TrayChevronOpen: false,
		VolumeGlyphAnimating: false,
		Hover: -1,
		Pressed: -1,
		HasLabel: false,
		Dragged: -1,
		HasMoved: false,
		DraggedTraySlot: -1,
		HasDraggedTrayKey: false,
		TrayHideTarget: false,
		HasTrayInsert: false,
		PullsOff: false,
		HasSwell: false,
		PillOpaque: true,
		Glass: false,
		HasChroma: false);

	[Fact]
	public void HoverAndLabelKeepStaticFrameCacheButSwellNeedsTheFullCanvas()
	{
		var withHover = Neutral with { Hover = 2, HasLabel = true };
		Assert.True(TaskbarFrameCachePolicy.AllowsStaticFrame(withHover));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(withHover with { HasSwell = true }));
	}

	[Fact]
	public void PressedInvalidatesStaticFrameCache()
	{
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { Hover = 2, Pressed = 2 }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { Pressed = 2 }));
		Assert.True(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { Hover = 2, Pressed = -1 }));
	}

	[Fact]
	public void GeometryAnimationsDragAndTranslucentThemesRejectStaticFrameCache()
	{
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { IsVertical = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { SlotAnimating = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { TrayChevronAnimating = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { VolumeGlyphAnimating = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { Dragged = 1 }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { HasMoved = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { DraggedTraySlot = 1 }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { HasDraggedTrayKey = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { TrayHideTarget = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { HasTrayInsert = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { HasSwell = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { PillOpaque = false }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { Glass = true }));
		Assert.False(TaskbarFrameCachePolicy.AllowsStaticFrame(Neutral with { HasChroma = true }));
	}

	[Fact]
	public void SwellStaysNeutralDuringHideAndReveal()
	{
		Assert.True(TaskbarSwellPolicy.ShouldSnapToNeutral(dockEnabled: true, hidden: true, revealMoving: false));
		Assert.True(TaskbarSwellPolicy.ShouldSnapToNeutral(dockEnabled: true, hidden: false, revealMoving: true));
		Assert.True(TaskbarSwellPolicy.ShouldSnapToNeutral(dockEnabled: false, hidden: false, revealMoving: false));
		Assert.False(TaskbarSwellPolicy.ShouldSnapToNeutral(dockEnabled: true, hidden: false, revealMoving: false));

		Assert.True(TaskbarSwellPolicy.CanFollowPointer(true, false, false, false, false, false, false, cursorValid: true));
		Assert.False(TaskbarSwellPolicy.CanFollowPointer(true, false, true, false, false, false, false, cursorValid: true));
		Assert.False(TaskbarSwellPolicy.CanFollowPointer(true, true, false, false, false, false, false, cursorValid: true));
		Assert.False(TaskbarSwellPolicy.CanFollowPointer(true, false, false, true, false, false, false, cursorValid: true));
		Assert.False(TaskbarSwellPolicy.CanFollowPointer(true, false, false, false, false, false, false, cursorValid: false));
	}

	[Fact]
	public void RevealTravelUsesDpiPhysicalPixels()
	{
		Assert.Equal(58, TaskbarRevealGeometry.GetTravelPixels(300, 46, 1f, 12f));
		Assert.Equal(87, TaskbarRevealGeometry.GetTravelPixels(300, 69, 1.5f, 12f));
		Assert.Equal(116, TaskbarRevealGeometry.GetTravelPixels(300, 92, 2f, 12f));
		Assert.Equal(90, TaskbarRevealGeometry.GetTravelPixels(90, 92, 2f, 12f));
	}

	[Fact]
	public void RevealTranslationMovesOutwardInPhysicalPixels()
	{
		Assert.Equal((0f, 58f), TaskbarRevealGeometry.GetTranslationPixels(58, TaskbarEdgeGeometry.Edge.Bottom));
		Assert.Equal((-58f, 0f), TaskbarRevealGeometry.GetTranslationPixels(58, TaskbarEdgeGeometry.Edge.Left));
		Assert.Equal((58f, 0f), TaskbarRevealGeometry.GetTranslationPixels(58, TaskbarEdgeGeometry.Edge.Right));
		Assert.Equal((0f, 0f), TaskbarRevealGeometry.GetTranslationPixels(0, TaskbarEdgeGeometry.Edge.Bottom));
	}

	[Fact]
	public void RevealHitOffsetMapsScreenTranslationThroughEdgeRotationAtDpi()
	{
		var bottom = TaskbarRevealGeometry.GetLayoutHitOffsetDip(58, 2f, TaskbarEdgeGeometry.Edge.Bottom);
		Assert.Equal(0f, bottom.Dx, 3);
		Assert.Equal(29f, bottom.Dy, 3);

		var left = TaskbarRevealGeometry.GetLayoutHitOffsetDip(58, 2f, TaskbarEdgeGeometry.Edge.Left);
		Assert.Equal(0f, left.Dx, 3);
		Assert.Equal(29f, left.Dy, 3);

		var right = TaskbarRevealGeometry.GetLayoutHitOffsetDip(58, 2f, TaskbarEdgeGeometry.Edge.Right);
		Assert.Equal(0f, right.Dx, 3);
		Assert.Equal(29f, right.Dy, 3);

		var leftMapping = TaskbarRevealGeometry.GetLayoutTranslationDip(10f, 20f, 2f, TaskbarEdgeGeometry.Edge.Left);
		Assert.Equal(10f, leftMapping.Dx, 3);
		Assert.Equal(-5f, leftMapping.Dy, 3);
		var rightMapping = TaskbarRevealGeometry.GetLayoutTranslationDip(10f, 20f, 2f, TaskbarEdgeGeometry.Edge.Right);
		Assert.Equal(10f, rightMapping.Dx, 3);
		Assert.Equal(5f, rightMapping.Dy, 3);
	}
}
