using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarLayoutBuilder
{
	public const float HorizontalInset = 10f;

	public const float SlotSpacing = 2f;

	public static TaskbarArrangement ArrangeSlots(IReadOnlyList<TaskbarSlot> slots)
	{
		List<PlacedSlot> placedSlots = new List<PlacedSlot>(slots.Count);
		float x = HorizontalInset;
		for (int index = 0; index < slots.Count; index++)
		{
			if (index > 0)
			{
				x += SlotSpacing;
			}
			placedSlots.Add(new PlacedSlot(slots[index], x));
			x += slots[index].Width;
		}
		return new TaskbarArrangement(placedSlots, x + HorizontalInset);
	}

	public static float MeasureWidth(IReadOnlyList<TaskbarSlot> slots)
	{
		return 2f * HorizontalInset + SlotSpacing * Math.Max(0, slots.Count - 1) + slots.Sum(slot => slot.Width);
	}

	public static IReadOnlyList<TaskbarSlot> FitSlotsToWidth(
		IReadOnlyList<TaskbarSlot> slots, float availableWidth, float trayOverflowWidth,
		float appOverflowWidth, Func<int, bool> isAppActive)
	{
		if (MeasureWidth(slots) <= availableWidth)
		{
			return slots;
		}
		List<TaskbarSlot> visibleSlots = new List<TaskbarSlot>(slots);
		while (MeasureWidth(visibleSlots) > availableWidth)
		{
			int lastTrayIndex = visibleSlots.FindLastIndex(slot => slot.Kind == TaskbarSlotKind.Tray);
			if (lastTrayIndex < 0)
			{
				break;
			}
			visibleSlots.RemoveAt(lastTrayIndex);
			if (!visibleSlots.Any(slot => slot.Kind == TaskbarSlotKind.TrayMore))
			{
				int firstTray = visibleSlots.FindIndex(slot => slot.Kind == TaskbarSlotKind.Tray);
				visibleSlots.Insert(firstTray >= 0 ? firstTray : lastTrayIndex, new TaskbarSlot(TaskbarSlotKind.TrayMore, trayOverflowWidth));
			}
		}
		if (MeasureWidth(visibleSlots) <= availableWidth)
		{
			return visibleSlots;
		}
		int lastAppIndex = visibleSlots.FindLastIndex(slot => slot.Kind == TaskbarSlotKind.App);
		if (lastAppIndex < 0)
		{
			return visibleSlots;
		}
		visibleSlots.Insert(lastAppIndex + 1, new TaskbarSlot(TaskbarSlotKind.AppsMore, appOverflowWidth, -1, ""));
		while (MeasureWidth(visibleSlots) > availableWidth)
		{
			int removalIndex = visibleSlots.FindLastIndex(slot => slot.Kind == TaskbarSlotKind.App && !isAppActive(slot.Index));
			if (removalIndex < 0)
			{
				removalIndex = visibleSlots.FindLastIndex(slot => slot.Kind == TaskbarSlotKind.App);
			}
			if (removalIndex < 0)
			{
				break;
			}
			visibleSlots.RemoveAt(removalIndex);
		}
		return visibleSlots;
	}

	public static int HitTestSlot(TaskbarArrangement arrangement, float x)
	{
		for (int index = 0; index < arrangement.Slots.Count; index++)
		{
			PlacedSlot placedSlot = arrangement.Slots[index];
			float right = placedSlot.X + placedSlot.Slot.Width;
			if (index + 1 < arrangement.Slots.Count && x >= right && x < arrangement.Slots[index + 1].X)
			{
				return ResolveDropIndex(arrangement, index, right, arrangement.Slots[index + 1].X, x);
			}
			if (!(x < placedSlot.X) && !(x >= right))
			{
				if (placedSlot.Slot.Kind != TaskbarSlotKind.Divider)
				{
					return index;
				}
				return -1;
			}
		}
		float desktopStart = 0f;
		if (arrangement.Slots.Count > 0)
		{
			PlacedSlot lastSlot = arrangement.Slots[^1];
			desktopStart = lastSlot.X + lastSlot.Slot.Width;
		}
		return FindDesktopSlotAt(arrangement, x, desktopStart);
	}

	internal static int ResolveDropIndex(TaskbarArrangement arrangement, int slotIndex, float previousEnd, float nextStart, float dropOffset)
	{
		int nearestIndex = ((dropOffset - previousEnd < nextStart - dropOffset) ? slotIndex : (slotIndex + 1));
		if (arrangement.Slots[nearestIndex].Slot.Kind != TaskbarSlotKind.Divider)
		{
			return nearestIndex;
		}
		return -1;
	}

	internal static int FindDesktopSlotAt(TaskbarArrangement arrangement, float offset, float desktopStart)
	{
		if (arrangement.Slots.Count != 0 && arrangement.Slots[^1].Slot.Kind == TaskbarSlotKind.Desktop
			&& offset >= desktopStart && offset < desktopStart + HorizontalInset)
		{
			return arrangement.Slots.Count - 1;
		}
		return -1;
	}

	public static float GetCenteredOffset(float availableWidth, float contentWidth)
	{
		return MathF.Max(0f, (availableWidth - contentWidth) / 2f);
	}
}
