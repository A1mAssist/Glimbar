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

// Projects active activities onto one primary and one companion slot. Arrival moves a new
// activity to the front, while a user swap pins the chosen primary until it ends or is closed.
public sealed class ActivitySlotCoordinator
{
	private readonly List<IslandActivity> _order = new();
	private readonly HashSet<IslandActivity> _active = new();
	private readonly HashSet<IslandActivity> _dismissed = new();
	private IslandActivity _pinned = IslandActivity.None;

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
			if (!_active.Add(activity))
			{
				return false;
			}
			_order.Remove(activity);
			_order.Insert(0, activity);
			_dismissed.Remove(activity);
			return true;
		}
		if (!_active.Remove(activity))
		{
			return false;
		}
		_order.Remove(activity);
		_dismissed.Remove(activity);
		if (_pinned == activity)
		{
			_pinned = IslandActivity.None;
		}
		return true;
	}

	// Slots stay still while the card is open; arrivals and endings are projected on collapse.
	public bool Refresh(bool freeze)
	{
		if (freeze)
		{
			return false;
		}
		IslandActivity nextPrimary = IslandActivity.None;
		IslandActivity nextCompanion = IslandActivity.None;
		if (_pinned != IslandActivity.None && IsEligible(_pinned))
		{
			nextPrimary = _pinned;
			nextCompanion = IsEligible(Companion) && Companion != nextPrimary ? Companion : NextEligible(nextPrimary);
		}
		else
		{
			nextPrimary = NextEligible(IslandActivity.None);
			nextCompanion = NextEligible(nextPrimary);
		}
		if (Primary == nextPrimary && Companion == nextCompanion)
		{
			return false;
		}
		Primary = nextPrimary;
		Companion = nextCompanion;
		Revision++;
		return true;
	}

	public bool SwapCompanion()
	{
		if (Companion == IslandActivity.None || !IsEligible(Companion))
		{
			return false;
		}
		IslandActivity chosen = Companion;
		_pinned = chosen;
		_order.Remove(chosen);
		_order.Insert(0, chosen);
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
		if (!_active.Contains(activity))
		{
			return false;
		}
		_dismissed.Add(activity);
		if (_pinned == activity)
		{
			_pinned = IslandActivity.None;
		}
		return true;
	}

	private bool IsEligible(IslandActivity activity)
	{
		return activity != IslandActivity.None && _active.Contains(activity) && !_dismissed.Contains(activity);
	}

	private IslandActivity NextEligible(IslandActivity after)
	{
		foreach (IslandActivity activity in _order)
		{
			if (IsEligible(activity) && activity != after)
			{
				return activity;
			}
		}
		return IslandActivity.None;
	}
}
