using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private BarTrayDrag? _trayDrag;
	private TrayPreview? _trayPreview;

	private sealed record BarTrayDrag(string Id, int SourceSlot);
	private sealed record TrayPreview(string Id, PixelPoint ScreenPoint, bool OverBar, bool HideTarget,
		string? BeforeKey, bool ShowGhost);

	private void HandleCaptureLost()
	{
		var trayDrag = _trayDrag;
		_trayDrag = null;
		ClearPointerState();
		if (trayDrag != null)
		{
			Win32NativeApi.GetCursorPos(out PixelPoint cursor);
			TrayDragEnded?.Invoke(trayDrag.Id, cursor, true);
		}
	}

	public void CancelPointerGesture()
	{
		var trayDrag = _trayDrag;
		bool hadPinDrag = _pinDrag != null;
		string? pinKey = GetDraggedSlotKey();
		bool active = trayDrag != null || hadPinDrag || _pressedSlotIndex >= 0 || _trayPreview != null || _dragSettleKey != null;
		_trayDrag = null;
		_pinDrag = null;
		_trayPreview = null;
		_pressedSlotIndex = -1;
		_hoveredSlotIndex = -1;
		_tooltipReady = false;
		if (hadPinDrag)
		{
			_dragReorderAnimation.ReturnToLayout(_layout, ReduceMotion);
			EndPinDragScale(pinKey);
		}
		if (!active) return;
		OverlayWindow.ReleaseMouseCapture();
		if (trayDrag != null)
		{
			Win32NativeApi.GetCursorPos(out PixelPoint cursor);
			TrayDragEnded?.Invoke(trayDrag.Id, cursor, true);
		}
		NeedsRedraw = true;
	}

	internal TaskbarTrayDrop FindTrayDrop(PixelPoint screenPoint, bool allowHide, string? excludeKey = null)
	{
		if (_hidden) return TaskbarTrayDrop.None;
		var (layoutX, layoutY) = ScreenToLayout(screenPoint.X, screenPoint.Y);
		if (!HitTestBar(layoutX, layoutY)) return TaskbarTrayDrop.None;
		float x = layoutX - GetSlotOriginX();
		int hit = TaskbarLayoutBuilder.HitTestSlot(_layout, x);
		return ResolveTrayDrop(_layout, x, allowHide, hit, excludeKey);
	}

	internal static TaskbarTrayDrop ResolveTrayDrop(TaskbarArrangement layout, float x, bool allowHide, int hit,
		string? excludeKey = null)
	{
		if (hit >= 0 && hit < layout.Slots.Count && layout.Slots[hit].Slot.Kind == TaskbarSlotKind.TrayMore && allowHide)
			return new TaskbarTrayDrop(TaskbarTrayDropZone.Hidden);
		var candidates = new List<PlacedSlot>();
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			TaskbarSlot slot = layout.Slots[index].Slot;
			if (slot.Kind == TaskbarSlotKind.Tray && (excludeKey == null || slot.Key != excludeKey))
				candidates.Add(layout.Slots[index]);
		}
		GetTrayDropRank(candidates, x, out int rank);
		return new TaskbarTrayDrop(TaskbarTrayDropZone.Bar,
			rank < candidates.Count ? candidates[rank].Slot.Key : null);
	}

	internal static void GetTrayDropRank(IReadOnlyList<PlacedSlot> candidates, float x, out int rank)
	{
		rank = 0;
		while (rank < candidates.Count && x >= candidates[rank].X + candidates[rank].Slot.Width / 2f) rank++;
	}

	public void SetTrayDragPreview(string id, PixelPoint screenPoint, bool overBar, bool hideTarget,
		string? beforeKey, bool showGhost = true)
	{
		_trayPreview = new TrayPreview(id, screenPoint, overBar, hideTarget, beforeKey, showGhost);
		NeedsRedraw = true;
	}

	public void ClearTrayDragPreview()
	{
		if (_trayPreview == null) return;
		_trayPreview = null;
		NeedsRedraw = true;
	}

	private Dictionary<int, float>? GetTrayDragOffsets(string id, string? beforeKey) =>
		GetTrayDragOffsets(_layout, id, beforeKey);

	internal static Dictionary<int, float>? GetTrayDragOffsets(TaskbarArrangement layout, string id, string? beforeKey)
	{
		var slots = new List<int>();
		int sourceSlot = -1;
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			var placed = layout.Slots[index];
			if (placed.Slot.Kind != TaskbarSlotKind.Tray) continue;
			if (placed.Slot.Key == id) sourceSlot = index;
			slots.Add(index);
		}
		if (sourceSlot < 0) return null;
		var remaining = slots.FindAll(index => index != sourceSlot);
		int insertion = remaining.Count;
		if (beforeKey != null)
		{
			insertion = remaining.FindIndex(index => layout.Slots[index].Slot.Key == beforeKey);
			if (insertion < 0) return null;
		}
		var final = new List<int>(remaining);
		final.Insert(insertion, sourceSlot);
		var offsets = new Dictionary<int, float>(final.Count);
		for (int rank = 0; rank < final.Count; rank++)
			if (final[rank] != sourceSlot) offsets[final[rank]] = layout.Slots[slots[rank]].X;
		return offsets;
	}

	private float? GetTrayInsertX(string? beforeKey) => GetTrayInsertX(_layout, beforeKey);

	internal static float? GetTrayInsertX(TaskbarArrangement layout, string? beforeKey)
	{
		float? lastStart = null;
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			var placed = layout.Slots[index];
			if (placed.Slot.Kind != TaskbarSlotKind.Tray) continue;
			if (placed.Slot.Key == beforeKey) return placed.X - TaskbarLayoutBuilder.SlotSpacing / 2f;
			lastStart = placed.X - TaskbarLayoutBuilder.SlotSpacing / 2f;
		}
		return beforeKey == null ? lastStart : null;
	}
}
