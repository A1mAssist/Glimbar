using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarSlotSorter
{
	public static int FindNearestSlotRank(TaskbarArrangement arrangement, IReadOnlyList<int> slotIndices, float x)
	{
		int closestRank = 0;
		float closestDistance = float.MaxValue;
		for (int index = 0; index < slotIndices.Count; index++)
		{
			PlacedSlot placedSlot = arrangement.Slots[slotIndices[index]];
			float distance = MathF.Abs(x - (placedSlot.X + placedSlot.Slot.Width / 2f));
			if (!(distance >= closestDistance))
			{
				closestDistance = distance;
				closestRank = index;
			}
		}
		return closestRank;
	}

	public static IReadOnlyList<T> MoveItem<T>(IReadOnlyList<T> items, int fromIndex, int toIndex)
	{
		if (fromIndex < 0 || fromIndex >= items.Count || toIndex < 0 || toIndex >= items.Count || fromIndex == toIndex)
		{
			return items;
		}
		List<T> reordered = items.ToList();
		T item = reordered[fromIndex];
		reordered.RemoveAt(fromIndex);
		reordered.Insert(toIndex, item);
		return reordered;
	}

	public static IReadOnlyList<T> OrderByKeySequence<T>(IReadOnlyList<T> items, Func<T, string> keyOf, IReadOnlyList<string> orderedKeys)
	{
		Dictionary<string, int> ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		for (int index = 0; index < orderedKeys.Count; index++)
		{
			ranks.TryAdd(orderedKeys[index], index);
		}
		return items.Select((item, originalIndex) => (Item: item, Rank: ranks.TryGetValue(keyOf(item), out int rank) ? rank : orderedKeys.Count + originalIndex))
			.OrderBy(entry => entry.Rank)
			.Select(entry => entry.Item)
			.ToArray();
	}
}
