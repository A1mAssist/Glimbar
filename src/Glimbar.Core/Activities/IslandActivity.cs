using System;
using System.Collections.Generic;

namespace Glimbar.Core.Activities;

public enum IslandActivity
{
	None,
	Media,
	FocusTimer,
	Call,
	Recording,
	Download,
	Export,
	Agent
}

// Activity order is independent of a pin or meeting preference, so removing either
// returns to the latest activity without losing any arrivals.
public sealed class ActivitySlotCoordinator
{
	private readonly List<IslandActivity> _order = new();
	private readonly HashSet<IslandActivity> _dismissed = new();

	public IReadOnlyList<IslandActivity> Activities => _order;

	public IslandActivity Pinned { get; private set; }

	public bool PrioritizeCall { get; set; }

	public IslandActivity PreferredPrimary => Pinned != IslandActivity.None ? Pinned
		: PrioritizeCall && IsEligible(IslandActivity.Call) ? IslandActivity.Call : IslandActivity.None;

	public IslandActivity Primary { get; private set; }

	public IslandActivity Companion { get; private set; }

	public int Revision { get; private set; }

	public bool SetActive(IslandActivity activity, bool active)
	{
		if (activity == IslandActivity.None)
		{
			return false;
		}
		if (active)
		{
			if (_order.Contains(activity))
				return false;
			_order.Insert(0, activity);
			return true;
		}
		if (!_order.Remove(activity))
			return false;
		_dismissed.Remove(activity);
		Unpin(activity);
		return true;
	}

	// The manager previews the next compact layout even when hover has frozen the drawn slots.
	public (IslandActivity Primary, IslandActivity Companion) Project()
	{
		IslandActivity primary = PreferredPrimary;
		if (primary == IslandActivity.None)
			primary = NextEligible(IslandActivity.None);
		if (PrioritizeCall && primary != IslandActivity.Call && IsEligible(IslandActivity.Call))
			return (primary, IslandActivity.Call);
		if (Pinned != IslandActivity.None)
		{
			IslandActivity other = primary == Companion ? Primary : Companion;
			if (IsEligible(other)) return (primary, other);
		}
		return (primary, NextEligible(primary));
	}

	// Slots stay still while the card is open; arrivals and endings are projected on collapse.
	public bool Refresh(bool freeze)
	{
		if (freeze)
		{
			return false;
		}
		var (nextPrimary, nextCompanion) = Project();
		if (Primary == nextPrimary && Companion == nextCompanion)
		{
			return false;
		}
		Primary = nextPrimary;
		Companion = nextCompanion;
		Revision++;
		return true;
	}

	public bool SwapCompanion() => Pin(Companion);

	public bool Switch(IslandActivity activity)
	{
		if (PreferredPrimary != IslandActivity.None || !IsEligible(activity))
			return false;
		_order.Remove(activity);
		_order.Insert(0, activity);
		return true;
	}

	public bool Pin(IslandActivity activity)
	{
		if (!IsEligible(activity) || Pinned == activity) return false;
		Pinned = activity;
		return true;
	}

	public bool Unpin(IslandActivity activity)
	{
		if (activity == IslandActivity.None || Pinned != activity) return false;
		Pinned = IslandActivity.None;
		return true;
	}

	public bool DismissCurrent()
	{
		if (Primary == IslandActivity.None)
		{
			return false;
		}
		return Dismiss(Primary);
	}

	public bool Dismiss(IslandActivity activity)
	{
		if (!_order.Contains(activity) || !_dismissed.Add(activity)) return false;
		Unpin(activity);
		return true;
	}

	public bool IsDismissed(IslandActivity activity) => _dismissed.Contains(activity);

	public bool Restore(IslandActivity activity) => _dismissed.Remove(activity);

	private bool IsEligible(IslandActivity activity)
	{
		return _order.Contains(activity) && !IsDismissed(activity);
	}

	private IslandActivity NextEligible(IslandActivity after)
	{
		foreach (IslandActivity activity in _order)
		{
			if (activity != after && !IsDismissed(activity))
			{
				return activity;
			}
		}
		return IslandActivity.None;
	}
}
