using System;
using System.Collections.Generic;

namespace Glimbar.Core.UiSupport;

public sealed class WorkItemSlot<TOwner> where TOwner : class
{
	public record struct WorkItemSlotClosure(TOwner Owner, int Thread, Func<bool> Done, Action Free);

	private readonly List<WorkItemSlotClosure> _slots = new List<WorkItemSlotClosure>();

	public void Add(TOwner owner, int slotId, Func<bool> isReady, Action action)
	{
		lock (_slots)
		{
			_slots.Add(new WorkItemSlotClosure(owner, slotId, isReady, action));
		}
	}

	public bool HasSlot(int slotId)
	{
		lock (_slots)
		{
			return _slots.Exists((WorkItemSlotClosure slot) => slot.Thread == slotId);
		}
	}

	public int RunReadySlots(int slotId, Action<Exception>? failed = null)
	{
		List<WorkItemSlotClosure> readySlots;
		lock (_slots)
		{
			if (_slots.Count == 0)
			{
				return 0;
			}
			var blockedOwners = new HashSet<TOwner>(ReferenceEqualityComparer.Instance);
			var readyIndices = new List<int>();
			for (int index = 0; index < _slots.Count; index++)
			{
				var slot = _slots[index];
				if (!blockedOwners.Contains(slot.Owner))
				{
					if (slot.Thread == slotId && slot.Done())
					{
						readyIndices.Add(index);
					}
					else
					{
						blockedOwners.Add(slot.Owner);
					}
				}
			}
			// Two equal entries may be separated by another slot for the same owner.
			readySlots = readyIndices.ConvertAll(index => _slots[index]);
			for (int index = readyIndices.Count - 1; index >= 0; index--)
			{
				_slots.RemoveAt(readyIndices[index]);
			}
		}
		InvokeAll(readySlots, failed);
		return readySlots.Count;
	}

	public int RunOwnerSlots(TOwner owner, Action<Exception>? failed = null)
	{
		List<WorkItemSlotClosure> ownerSlots;
		lock (_slots)
		{
			ownerSlots = _slots.FindAll(slot => ReferenceEquals(slot.Owner, owner));
			_slots.RemoveAll(slot => ReferenceEquals(slot.Owner, owner));
		}
		InvokeAll(ownerSlots, failed);
		return ownerSlots.Count;
	}

	private static void InvokeAll(List<WorkItemSlotClosure> ready, Action<Exception>? failed)
	{
		foreach (WorkItemSlotClosure slot in ready)
		{
			try
			{
				slot.Free();
			}
			catch (Exception error)
			{
				failed?.Invoke(error);
			}
		}
	}
}
