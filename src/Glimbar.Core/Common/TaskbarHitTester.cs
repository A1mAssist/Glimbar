using System;
using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Core.Common;

public static class TaskbarHitTester
{
	public static bool IsNearActiveSlot(int hoveredIndex, int activeIndex, float dx, float dy, bool enabled)
	{
		if (hoveredIndex < 0 || !enabled)
		{
			return false;
		}
		if (activeIndex == hoveredIndex)
		{
			return true;
		}
		if (MathF.Abs(dx) < 8f)
		{
			return MathF.Abs(dy) < 8f;
		}
		return false;
	}

	public static int IndexOfMatchingSlot(TaskbarSlot slot, IReadOnlyList<PlacedSlot> placedSlots)
	{
		for (int index = 0; index < placedSlots.Count; index++)
		{
			TaskbarSlot taskbarSlot = placedSlots[index].Slot;
			if (taskbarSlot.Kind == slot.Kind && taskbarSlot.Key == slot.Key && (taskbarSlot.Key.Length > 0 || taskbarSlot.Index == slot.Index))
			{
				return index;
			}
		}
		return -1;
	}
}
