using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarSlotAnimation
{
	private readonly List<Motion> _motions = [];
	private PlacedSlot[] _frameSlots = [];
	private TaskbarArrangement? _frame;
	private TaskbarArrangement _target = TaskbarLayoutBuilder.ArrangeSlots(Array.Empty<TaskbarSlot>());
	private float _progress = 1f;
	private bool _moving;
	private float _fromWidth;
	private float _targetWidth;

	public bool IsMoving => _moving;
	public float Progress => Math.Clamp(_progress, 0f, 1f);
	public float Width => Lerp(_fromWidth, _targetWidth, Progress);
	public float TargetWidth => _targetWidth;
	public TaskbarArrangement TargetLayout => _target;

	public bool Start(TaskbarArrangement target, TaskbarScene? previousScene)
	{
		if (IsSameTarget(_target, target))
			return false;

		var old = _motions.Select(motion => motion.At(Progress)).ToList();
		// Keep a fading icon at its screen position while the centred bar contracts.
		float centreShift = (target.Width - Width) / 2f;
		var next = new List<Motion>(target.Slots.Count + old.Count);
		var matched = new bool[old.Count];
		for (int targetIndex = 0; targetIndex < target.Slots.Count; targetIndex++)
		{
			PlacedSlot destination = target.Slots[targetIndex];
			int oldIndex = FindMatching(old, destination.Slot, matched);
			if (oldIndex >= 0)
			{
				matched[oldIndex] = true;
				var start = old[oldIndex];
				next.Add(new Motion(destination.Slot, targetIndex, start.X, destination.X, start.Width,
					destination.Slot.Width, start.Opacity, 1f, start.Scale, 1f, null));
				continue;
			}

			bool entering = previousScene != null && destination.Slot.Kind is TaskbarSlotKind.App or TaskbarSlotKind.Launchpad;
			next.Add(new Motion(destination.Slot, targetIndex, entering ? destination.X - centreShift : destination.X, destination.X,
				destination.Slot.Width, destination.Slot.Width, entering ? 0f : 1f, 1f, entering ? 0.76f : 1f, 1f, null));
		}

		for (int index = 0; index < old.Count; index++)
		{
			var visual = old[index];
			if (matched[index])
				continue;

			if (visual.TargetIndex >= 0 && visual.Slot.Kind == TaskbarSlotKind.App
				&& TryFindApp(previousScene, visual.Slot.Key, out TaskbarScene? exitScene, out TaskbarSlot exitSlot))
			{
				next.Add(new Motion(exitSlot, -1, visual.X, visual.X + centreShift, visual.Width, visual.Width,
					visual.Opacity, 0f, visual.Scale, 0.76f, exitScene));
			}
			else if (visual.Opacity > 0f && (visual.TargetIndex < 0 || visual.Slot.Kind == TaskbarSlotKind.Launchpad))
			{
				next.Add(new Motion(visual.Slot, -1, visual.X, visual.X + centreShift, visual.Width, visual.Width,
					visual.Opacity, 0f, visual.Scale, 0.76f, visual.Scene ?? previousScene));
			}
		}

		_fromWidth = Width;
		_targetWidth = target.Width;
		_target = target;
		_motions.Clear();
		_motions.AddRange(next);
		_progress = 0f;
		_moving = true;
		_frameSlots = new PlacedSlot[target.Slots.Count];
		_frame = new TaskbarArrangement(_frameSlots, _fromWidth);
		UpdateFrame();
		return true;
	}

	public void SnapTo(TaskbarArrangement target)
	{
		_target = target;
		_fromWidth = _targetWidth = target.Width;
		_frame = null;
		_motions.Clear();
		for (int index = 0; index < target.Slots.Count; index++)
		{
			PlacedSlot slot = target.Slots[index];
			_motions.Add(new Motion(slot.Slot, index, slot.X, slot.X, slot.Slot.Width, slot.Slot.Width, 1f, 1f, 1f, 1f, null));
		}
		_progress = 1f;
		_moving = false;
	}

	public bool Advance(float progress, bool settled, bool reduceMotion)
	{
		if (!IsMoving)
			return false;

		if (reduceMotion)
			_progress = 1f;
		else
			_progress = Math.Max(_progress, Math.Clamp(progress, 0f, 1f));

		if (reduceMotion || settled || _progress >= 1f)
		{
			_progress = 1f;
			_moving = false;
			_frame = null;
			_motions.RemoveAll(motion => motion.TargetIndex < 0);
			return true;
		}
		UpdateFrame();
		return true;
	}

	private void UpdateFrame()
	{
		_frame!.Width = Width;
		for (int index = 0; index < _frameSlots.Length; index++)
		{
			Motion motion = _motions[index];
			_frameSlots[index] = new PlacedSlot(motion.Slot with { Width = motion.WidthAt(_progress) }, motion.XAt(_progress));
		}
	}

	// Only the overlay owns this frame. Painting and hit testing see the same geometry.
	public TaskbarArrangement GetLayout() => _frame ?? _target;
	public int Count => _motions.Count;
	public TaskbarSlotVisual this[int index] => _motions[index].At(_progress);

	private static int FindMatching(IReadOnlyList<TaskbarSlotVisual> visuals, TaskbarSlot slot, bool[] matched)
	{
		for (int index = 0; index < visuals.Count; index++)
		{
			if (!matched[index] && SameSlot(visuals[index].Slot, slot))
				return index;
		}
		return -1;
	}

	private static bool SameSlot(TaskbarSlot left, TaskbarSlot right) => left.Kind == right.Kind
		&& (left.Key.Length > 0 || right.Key.Length > 0 ? string.Equals(left.Key, right.Key, StringComparison.Ordinal) : left.Index == right.Index);

	private static bool TryFindApp(TaskbarScene? scene, string key, out TaskbarScene? appScene, out TaskbarSlot slot)
	{
		if (scene is not null)
		{
			for (int index = 0; index < scene.Apps.Count; index++)
			{
				if (string.Equals(scene.Apps[index].AppKey, key, StringComparison.Ordinal) && !scene.Apps[index].IsPinned)
				{
					appScene = scene;
					slot = new TaskbarSlot(TaskbarSlotKind.App, 0f, index, key);
					return true;
				}
			}
		}
		appScene = null;
		slot = default;
		return false;
	}

	private static bool IsSameTarget(TaskbarArrangement left, TaskbarArrangement right)
	{
		if (left.Width != right.Width || left.Slots.Count != right.Slots.Count)
			return false;
		for (int index = 0; index < left.Slots.Count; index++)
			if (left.Slots[index] != right.Slots[index])
				return false;
		return true;
	}

	private static float Lerp(float from, float to, float progress) => from + (to - from) * progress;

	private readonly record struct Motion(TaskbarSlot Slot, int TargetIndex, float FromX, float ToX, float FromWidth,
		float ToWidth, float FromOpacity, float ToOpacity, float FromScale, float ToScale, TaskbarScene? Scene)
	{
		public float XAt(float progress) => Lerp(FromX, ToX, progress);
		public float WidthAt(float progress) => Lerp(FromWidth, ToWidth, progress);
		public float OpacityAt(float progress) => Lerp(FromOpacity, ToOpacity, progress);
		public float ScaleAt(float progress) => Lerp(FromScale, ToScale, progress);
		public TaskbarSlotVisual At(float progress) => new(Slot, TargetIndex, XAt(progress), WidthAt(progress), OpacityAt(progress), ScaleAt(progress), Scene);
	}
}

internal readonly record struct TaskbarSlotVisual(
	TaskbarSlot Slot, int TargetIndex, float X, float Width, float Opacity, float Scale, TaskbarScene? Scene);
