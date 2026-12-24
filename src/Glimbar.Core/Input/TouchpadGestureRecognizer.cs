using System;

namespace Glimbar.Core.Input;

// Positions are in physical millimetres. Lifted contacts still occupy slots in the report.
public readonly record struct TouchpadContact(uint Id, double X, double Y, bool Tip = true, bool Confidence = true);

public sealed class TouchpadGestureRecognizer
{
	public const int TimeoutMs = 160;
	public const double FullDistance = 20;
	private const int MaxContacts = 5;
	private const double TapSlop = 2, LockDistance = 2.5, SwipeDistance = 12, FlickDistance = 5;
	private const double JoinMs = 220, ReleaseMs = 100, StableMs = 18, TapMs = 240;
	private readonly TouchpadContact[] _frame = new TouchpadContact[MaxContacts];
	private readonly TouchpadContact[] _origins = new TouchpadContact[4];
	private int _expected, _received, _fingers;
	private ushort _scan;
	private bool _button, _blocked, _moved;
	private double _elapsed, _joined, _released, _motionStart, _distance, _peak;
	private TouchpadDirection? _direction;

	public bool HasPendingInput => _expected != 0 || _fingers != 0 || _blocked;

	// A hybrid frame starts with the total slot count. Its continuations carry count zero
	// and the same 100-us scan time, even when delivered by a later WM_INPUT.
	public TouchpadGesture? ProcessReport(ushort scanTime, int contactCount, ReadOnlySpan<TouchpadContact> slots,
		bool buttonPressed = false)
	{
		if (contactCount is < 0 or > MaxContacts || (_expected != 0 && (contactCount != 0 || scanTime != _scan)))
			return Reset(true);
		if (_expected == 0)
		{
			if (contactCount == 0)
			{
				foreach (var slot in slots)
					if (slot.Tip) return Reset(true); // Orphan continuation, not a lift.
			}
			double delta = unchecked((ushort)(scanTime - _scan)) / 10.0;
			if (_fingers != 0 && delta >= TimeoutMs)
				return Reset(contactCount != 0);
			_elapsed = _fingers == 0 ? 0 : _elapsed + delta;
			_scan = scanTime;
			_expected = contactCount;
			_received = 0;
			_button = false;
		}
		_button |= buttonPressed;
		int take = Math.Min(slots.Length, _expected - _received);
		if (take == 0 && _expected != 0)
			return Cancel();
		slots[..take].CopyTo(_frame.AsSpan(_received));
		_received += take;
		if (_received < _expected)
			return null;
		_expected = 0;
		return ProcessFrame();
	}

	public TouchpadGesture? Cancel() => Reset(blockUntilLift: false);

	private TouchpadGesture? Reset(bool blockUntilLift, TouchpadGesture? result = null)
	{
		if (_direction is { } axis)
			result ??= new(_fingers, axis, TouchpadPhase.Cancel, 0);
		_expected = _fingers = 0;
		_peak = _distance = 0;
		_direction = null;
		_blocked = blockUntilLift;
		return result;
	}

	private TouchpadGesture? ProcessFrame()
	{
		int down = 0;
		bool invalid = _button;
		for (int i = 0; i < _received; i++)
		{
			TouchpadContact point = _frame[i];
			if (!point.Tip)
				continue;
			invalid |= !point.Confidence || !double.IsFinite(point.X) || !double.IsFinite(point.Y)
				|| FindContact(_frame.AsSpan(0, down), point.Id) >= 0;
			_frame[down++] = point;
		}
		if (_blocked || invalid || down > 4)
			return Reset(down > 0);
		if (_fingers == 0 && down == 0)
			return null;

		ReadOnlySpan<TouchpadContact> points = _frame.AsSpan(0, down);
		ReadOnlySpan<TouchpadContact> origins = _origins.AsSpan(0, _fingers);
		int matched = 0;
		double dx = 0, dy = 0;
		foreach (var point in points)
		{
			int index = FindContact(origins, point.Id);
			if (index < 0)
				continue;
			matched++;
			double x = point.X - origins[index].X, y = point.Y - origins[index].Y;
			_moved |= x * x + y * y > TapSlop * TapSlop;
			dx += x;
			dy += y;
		}
		if (matched != Math.Min(_fingers, down))
			return Reset(true);
		if (down < _fingers)
		{
			// A staggered four-finger lift must never begin a second, three-finger gesture.
			if (_released < 0)
				_released = _elapsed;
			if (_elapsed - _released > ReleaseMs)
			{
				// A trailing finger should neither erase a completed swipe nor start another one.
				if (_direction == null || _distance < SwipeDistance) return Reset(down > 0);
				return Finish(blockUntilLift: down > 0);
			}
			return down == 0 ? Finish() : null;
		}
		if (_fingers > 0 && _released >= 0)
			return Reset(true);
		if (down > _fingers)
		{
			if (_elapsed > JoinMs || _peak >= FullDistance)
				return Reset(true);
			// The short fourth finger may land just after three moving fingers lock a direction.
			// Retract that preview and require fresh motion from all four contacts.
			TouchpadGesture? cancelled = _direction is { } axis ? new(_fingers, axis, TouchpadPhase.Cancel, 0) : null;
			_direction = null;
			if (_fingers == 0)
				_moved = false;
			points.CopyTo(_origins);
			_fingers = down;
			_released = -1;
			_joined = _motionStart = _elapsed;
			_peak = _distance = 0;
			return cancelled;
		}
		return down >= 3 ? Move(points, dx / down, dy / down) : null;
	}

	private TouchpadGesture? Move(ReadOnlySpan<TouchpadContact> points, double dx, double dy)
	{
		if (_direction is not { } axis)
		{
			double x = Math.Abs(dx), y = Math.Abs(dy);
			double major = Math.Max(x, y);
			if (major < 1)
				_motionStart = _elapsed;
			if (_elapsed - _joined < StableMs || major < LockDistance || major < 1.25 * Math.Min(x, y))
				return null;
			axis = x > y ? (dx < 0 ? TouchpadDirection.Left : TouchpadDirection.Right)
				: (dy < 0 ? TouchpadDirection.Up : TouchpadDirection.Down);
		}
		double distance = Project(axis, dx, dy);
		// A pinch or a single moving finger can move the centroid without being a swipe. One lagging
		// or pivoting finger is normal on a wide horizontal swipe, so most contacts must agree.
		int supporting = 0;
		double opposingLimit = -Math.Max(1.0, distance * 0.25);
		double upper = distance * 1.8;
		bool opposing = false;
		foreach (var point in points)
		{
			var origin = _origins[FindContact(_origins.AsSpan(0, _fingers), point.Id)];
			double projection = Project(axis, point.X - origin.X, point.Y - origin.Y);
			opposing |= projection < opposingLimit;
			if (projection >= distance * 0.3 && projection <= upper)
				supporting++;
		}
		if (opposing || supporting < Math.Max(2, points.Length - 1))
			return _direction.HasValue ? Reset(true) : null;
		_direction = axis;
		bool full = _distance == _peak && _peak >= FullDistance;
		_peak = Math.Max(_peak, distance);
		if (axis is TouchpadDirection.Left or TouchpadDirection.Right)
		{
			if (distance <= 0.8)
				return Reset(true);
			if (distance == _distance)
				return null;
			_distance = distance;
			return new(_fingers, axis, TouchpadPhase.Update, Math.Min(1, distance / FullDistance)) { Distance = distance };
		}
		// Even a swipe past full travel should start unwinding as soon as the fingers turn back.
		double travel = distance - Math.Max(0, _peak - FullDistance);
		if (travel <= 0.8)
			return Reset(true);
		if (distance == _distance)
			return null;
		_distance = distance;
		if (full && distance == _peak)
			return null;
		return new(_fingers, axis, TouchpadPhase.Update, Math.Min(1, travel / FullDistance)) { Distance = distance };
	}

	private TouchpadGesture? Finish(bool blockUntilLift = false)
	{
		TouchpadGesture? gesture = null;
		if (_direction is { } direction)
		{
			// Short swipes count only at flick speed (100 mm/s); undoing the motion wins over speed.
			bool flick = _distance >= FlickDistance && _distance * 10 >= _released - _motionStart;
			// Horizontal swipes can settle back onto an earlier ring card and still commit there.
			bool settled = direction is TouchpadDirection.Left or TouchpadDirection.Right || _peak - _distance < 3;
			if ((_distance >= SwipeDistance || flick) && settled)
				gesture = new(_fingers, direction, TouchpadPhase.Commit, 1);
		}
		else if (_fingers >= 3 && !_moved && _elapsed <= TapMs && _released - _joined >= StableMs)
			gesture = new(_fingers, TouchpadDirection.Tap, TouchpadPhase.Commit, 1);
		return Reset(blockUntilLift, gesture);
	}

	private static int FindContact(ReadOnlySpan<TouchpadContact> contacts, uint id)
	{
		for (int i = 0; i < contacts.Length; i++)
			if (contacts[i].Id == id)
				return i;
		return -1;
	}

	private static double Project(TouchpadDirection direction, double dx, double dy) => direction switch
	{
		TouchpadDirection.Up => -dy,
		TouchpadDirection.Down => dy,
		TouchpadDirection.Left => -dx,
		_ => dx
	};
}
