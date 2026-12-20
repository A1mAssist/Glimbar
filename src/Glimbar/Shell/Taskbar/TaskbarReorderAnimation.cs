using System;
using System.Collections.Generic;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarReorderAnimation
{
	private static readonly SpringSpec FollowSpec = SpringSpec.FromResponse(0.24f, 0.88f);
	private readonly Dictionary<string, SpringState> _positions = new(StringComparer.Ordinal);
	private bool _waitingForLayout;

	public bool IsMoving
	{
		get
		{
			foreach (SpringState state in _positions.Values)
				if (!state.IsSettled) return true;
			return false;
		}
	}

	public bool WaitingForLayout => _waitingForLayout;

	public void Begin(TaskbarArrangement layout, IReadOnlyDictionary<int, float> offsets, int draggedIndex)
	{
		_positions.Clear();
		_waitingForLayout = false;
		foreach (var (index, x) in offsets)
		{
			if (index == draggedIndex || index < 0 || index >= layout.Slots.Count) continue;
			string key = layout.Slots[index].Slot.Key;
			if (key.Length > 0) _positions[key] = new SpringState(FollowSpec, x);
		}
	}

	public void SetTargets(TaskbarArrangement layout, IReadOnlyDictionary<int, float> offsets, int draggedIndex, bool snap)
	{
		foreach (var (index, x) in offsets)
		{
			if (index == draggedIndex || index < 0 || index >= layout.Slots.Count) continue;
			if (!_positions.TryGetValue(layout.Slots[index].Slot.Key, out SpringState? state)) continue;
			if (snap) state.SnapTo(x);
			else state.SetTarget(x);
		}
	}

	public void ReturnToLayout(TaskbarArrangement layout, bool snap)
	{
		_waitingForLayout = false;
		RetargetToLayout(layout, snap);
	}

	public void WaitForLayout() => _waitingForLayout = true;

	public bool RetargetIfWaiting(TaskbarArrangement layout, bool snap)
	{
		if (!_waitingForLayout) return false;
		_waitingForLayout = false;
		RetargetToLayout(layout, snap);
		return true;
	}

	private void RetargetToLayout(TaskbarArrangement layout, bool snap)
	{
		var missing = new List<string>();
		foreach (var (key, state) in _positions)
		{
			PlacedSlot? destination = null;
			foreach (PlacedSlot slot in layout.Slots)
			{
				if (slot.Slot.Kind == TaskbarSlotKind.App && slot.Slot.Key == key)
				{
					destination = slot;
					break;
				}
			}
			if (destination is not { } placed)
			{
				missing.Add(key);
				continue;
			}
			if (snap) state.SnapTo(placed.X);
			else state.SetTarget(placed.X);
		}
		foreach (string key in missing) _positions.Remove(key);
	}

	public Dictionary<int, float>? GetOffsets(TaskbarArrangement layout)
	{
		if (_positions.Count == 0) return null;
		Dictionary<int, float>? offsets = null;
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			PlacedSlot placed = layout.Slots[index];
			if (placed.Slot.Kind != TaskbarSlotKind.App || !_positions.TryGetValue(placed.Slot.Key, out SpringState? state)) continue;
			offsets ??= new Dictionary<int, float>(_positions.Count);
			offsets[index] = state.Position;
		}
		return offsets;
	}

	public bool Advance(float deltaSeconds, bool reduceMotion)
	{
		bool changed = false;
		foreach (SpringState state in _positions.Values)
		{
			if (state.IsSettled) continue;
			float before = state.Position;
			if (reduceMotion) state.SnapTo(state.Target);
			else state.Step(deltaSeconds);
			if (MathF.Abs(state.Position - before) > 0.0001f || state.IsSettled) changed = true;
		}
		return changed;
	}

	public bool ClearIfSettled(bool activeDrag)
	{
		if (activeDrag || _waitingForLayout || IsMoving || _positions.Count == 0) return false;
		_positions.Clear();
		return true;
	}
}
