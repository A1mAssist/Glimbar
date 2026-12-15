using System.Collections.Generic;
using Glimbar.Windowing;

namespace Glimbar.App;

// A game that previously confined its cursor may release it while a menu is open.
internal sealed class CursorConfinementHistory
{
	private const int Capacity = 32;
	private const double ConfinementRatio = 0.9;
	private readonly HashSet<int> _seen = [];
	private readonly Queue<int> _order = new();

	public bool IsReleased(int pid, NativeRect clip, NativeRect screen)
	{
		if (pid == 0)
			return false;
		if (clip.Width >= screen.Width * ConfinementRatio && clip.Height >= screen.Height * ConfinementRatio)
			return _seen.Contains(pid);
		if (_seen.Add(pid))
		{
			_order.Enqueue(pid);
			if (_order.Count > Capacity)
				_seen.Remove(_order.Dequeue());
		}
		return false;
	}
}
