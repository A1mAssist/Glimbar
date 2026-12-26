using System.Collections.Generic;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Taskbar.Model;

public sealed class TaskbarAppWheel
{
	private (string Key, int AudioId) _target;
	private int _carry;

	public (int Volume, int Windows) Consume(string appKey, int audioId, int delta,
		bool volumeEnabled, bool switchWindows, bool shift)
	{
		bool cycle = switchWindows && (!volumeEnabled || shift);
		if (!cycle && (!volumeEnabled || audioId == 0))
		{
			_carry = 0;
			return default;
		}

		// Precision wheels may send several partial notches across different apps or modifiers.
		var target = (appKey, cycle ? 0 : audioId);
		var (steps, carry) = WheelStepAccumulator.Accumulate(_target == target ? _carry : 0, delta);
		_target = target;
		_carry = carry;
		return cycle ? (0, steps) : (-steps, 0);
	}

	public static nint WindowTarget(IReadOnlyList<TaskWindow> windows, int activeIndex, int steps)
	{
		if (windows.Count < 2 || steps == 0) return 0;
		if (activeIndex < 0) activeIndex = steps > 0 ? -1 : 0;
		int index = (activeIndex + steps % windows.Count + windows.Count) % windows.Count;
		return windows[index].Handle;
	}
}
