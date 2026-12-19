using System;
using Glimbar.Core.Common;

namespace Glimbar.Core.Taskbar.Model;

public readonly record struct TaskbarFrameCacheConditions(
	bool IsVertical,
	bool SlotAnimating,
	bool TrayChevronAnimating,
	bool TrayChevronOpen,
	bool VolumeGlyphAnimating,
	int Hover,
	int Pressed,
	bool HasLabel,
	int Dragged,
	bool HasMoved,
	int DraggedTraySlot,
	bool HasDraggedTrayKey,
	bool TrayHideTarget,
	bool HasTrayInsert,
	bool PullsOff,
	bool HasSwell,
	bool PillOpaque,
	bool Glass,
	bool HasChroma);

public static class TaskbarFrameCachePolicy
{
	public static bool AllowsStaticFrame(in TaskbarFrameCacheConditions conditions)
	{
		return !conditions.IsVertical && !conditions.SlotAnimating && !conditions.TrayChevronAnimating &&
			!conditions.TrayChevronOpen && !conditions.VolumeGlyphAnimating && conditions.Pressed < 0 &&
			conditions.Dragged < 0 && !conditions.HasMoved && conditions.DraggedTraySlot < 0 &&
			!conditions.HasDraggedTrayKey && !conditions.TrayHideTarget && !conditions.HasTrayInsert &&
			!conditions.PullsOff && !conditions.HasSwell && conditions.PillOpaque && !conditions.Glass && !conditions.HasChroma;
	}
}

public static class TaskbarSwellPolicy
{
	public static bool ShouldSnapToNeutral(bool dockEnabled, bool hidden, bool revealMoving) =>
		!dockEnabled || hidden || revealMoving;

	public static bool CanFollowPointer(bool dockEnabled, bool hidden, bool revealMoving, bool pinDragging,
		bool trayDragging, bool trayPreview, bool dragSettling, bool cursorValid) =>
		dockEnabled && !hidden && !revealMoving && !pinDragging && !trayDragging && !trayPreview &&
		!dragSettling && cursorValid;
}

public static class TaskbarRevealGeometry
{
	public static int GetTravelPixels(int windowThicknessPixels, int stripThicknessPixels, float dpiScale, float paddingDip) =>
		Math.Min(windowThicknessPixels, stripThicknessPixels + (int)MathF.Ceiling(paddingDip * dpiScale));

	public static (float Dx, float Dy) GetTranslationPixels(int offsetPixels, TaskbarEdgeGeometry.Edge edge) => edge switch
	{
		TaskbarEdgeGeometry.Edge.Left => (-offsetPixels, 0f),
		TaskbarEdgeGeometry.Edge.Right => (offsetPixels, 0f),
		_ => (0f, offsetPixels),
	};

	// Screen reveal translations pass through the edge rotation; map them back into unrotated layout DIPs.
	public static (float Dx, float Dy) GetLayoutTranslationDip(float screenDx, float screenDy, float dpiScale,
		TaskbarEdgeGeometry.Edge edge)
	{
		float dx = screenDx / dpiScale;
		float dy = screenDy / dpiScale;
		return edge switch
		{
			TaskbarEdgeGeometry.Edge.Left => (dy, -dx),
			TaskbarEdgeGeometry.Edge.Right => (dy, dx),
			_ => (dx, dy),
		};
	}

	public static (float Dx, float Dy) GetLayoutHitOffsetDip(int offsetPixels, float dpiScale,
		TaskbarEdgeGeometry.Edge edge)
	{
		var (dx, dy) = GetTranslationPixels(offsetPixels, edge);
		return GetLayoutTranslationDip(dx, dy, dpiScale, edge);
	}
}

