using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;

namespace Glimbar.App;

// All timestamps come from the same monotonic clock, in seconds.
internal sealed class IslandHoverState
{
	private const double DragDelay = 0.25;
	private const double GracePeriod = 10;
	private double? _hoverStartedAt;
	private double? _leaveStartedAt;
	private double? _dragStartedAt;
	private double? _keepOpenUntil;
	private bool _waitForExit;
	private bool _wasLeftButtonDown;
	private bool _pressedInsideCompact;
	private bool _pointerEntered;
	private double? _nextDeadline;

	public HoverDelays Delays { get; set; } = HoverDelays.FromMilliseconds(HoverDelays.DefaultDelayMilliseconds);
	public bool ReduceMotion { get; set; }
	public bool IsOpen { get; private set; }
	public bool IsHeldOpen { get; private set; }
	public bool IsPointerEngaged => IsOpen || IsHeldOpen || _hoverStartedAt.HasValue;
	public double? NextDeadline => _nextDeadline;
	public event Action<bool, bool, string>? OpenRequested;

	public void SetOpen(bool open, string reason)
	{
		bool changed = open != IsOpen;
		IsOpen = open;
		_leaveStartedAt = null;
		_nextDeadline = null;
		OpenRequested?.Invoke(open, changed, reason);
	}

	public void CloseUntilPointerLeaves()
	{
		IsHeldOpen = false;
		_keepOpenUntil = null;
		SetOpen(false, "closed by the app (a click on a button that opens something else)");
		_waitForExit = true;
	}

	public void SetHeldOpen(bool hold)
	{
		IsHeldOpen = hold;
		_waitForExit = false;
		_keepOpenUntil = null;
		_pointerEntered = false;
		SetOpen(hold, hold ? "held open by the app (the tour or the phone code)" : "let go by the app");
	}

	public void ReleaseOpenHold()
	{
		IsHeldOpen = false;
		_pointerEntered = false;
	}

	public void Cancel(string reason)
	{
		bool wasOpen = IsOpen || IsHeldOpen;
		IsHeldOpen = false;
		_hoverStartedAt = null;
		_leaveStartedAt = null;
		_dragStartedAt = null;
		_keepOpenUntil = null;
		_waitForExit = false;
		_wasLeftButtonDown = false;
		_pressedInsideCompact = false;
		_pointerEntered = false;
		_nextDeadline = null;
		if (wasOpen)
			SetOpen(false, reason);
	}

	public void SetOpenWithGracePeriod(bool open, double now, string reason)
	{
		ReleaseOpenHold();
		_waitForExit = false;
		_keepOpenUntil = open ? now + GracePeriod : null;
		SetOpen(open, (open ? "opened by " : "closed by ") + reason);
	}

	public bool Update(double now, IslandMode mode, bool overlay, bool inside, bool insideCompact,
		bool visible, bool leftDown, bool clickOutside, bool canDragOpen, bool suppressOpen = false)
	{
		_nextDeadline = null;
		if (leftDown && !_wasLeftButtonDown)
		{
			_pressedInsideCompact = insideCompact;
			if (IsOpen && mode == IslandMode.Expanded && clickOutside)
			{
				SetOpen(false, "a click fell through the open card");
				_waitForExit = true;
			}
		}
		_wasLeftButtonDown = leftDown;

		bool draggingOverIsland = leftDown && !_pressedInsideCompact && visible && insideCompact &&
			!overlay && !IsOpen && !_waitForExit && mode != IslandMode.Overlay && canDragOpen && !suppressOpen;
		if (draggingOverIsland)
		{
			_dragStartedAt ??= now;
			if (now - _dragStartedAt.Value >= DragDelay)
				SetOpen(true, "a held button (a file drag) rested on it");
		}
		else
			_dragStartedAt = null;

		inside |= leftDown && IsOpen && insideCompact && visible;
		if (!inside)
		{
			OnLeave(now, visible, overlay);
			return false;
		}

		_leaveStartedAt = null;
		if (!IsOpen && suppressOpen)
			_hoverStartedAt = null;
		if (!IsOpen && leftDown && _pressedInsideCompact)
			_hoverStartedAt = now;
		_hoverStartedAt ??= now;
		double delay = overlay ? Delays.Overlay : mode switch
		{
			IslandMode.Hidden => Delays.Hidden,
			IslandMode.Slim => Delays.Slim,
			_ => Delays.Normal
		};
		if (!IsOpen && !suppressOpen && !_waitForExit)
		{
			double dueAt = _hoverStartedAt.Value + delay;
			if (now >= dueAt)
				SetOpen(true, visible ? "the pointer rested on it" : "a hidden pointer rested on it");
			else
				_nextDeadline = dueAt;
		}
		if (IsOpen)
			_pointerEntered = true;
		return true;
	}

	private void OnLeave(double now, bool visible, bool overlay)
	{
		_hoverStartedAt = null;
		_waitForExit = false;
		if (!IsOpen || IsHeldOpen || (!_pointerEntered && now < _keepOpenUntil))
		{
			_leaveStartedAt = null;
			_nextDeadline = null;
			return;
		}
		_leaveStartedAt ??= now;
		if (!HoverDelays.HasSettled(_leaveStartedAt.Value, now, overlay || !visible || ReduceMotion, ReduceMotion))
		{
			_nextDeadline = _leaveStartedAt.Value + HoverDelays.SettleDelaySeconds;
			return;
		}
		SetOpen(false, !visible ? "the pointer was hidden" :
			overlay ? "the pointer left it over a game" : "the pointer left it");
		_keepOpenUntil = null;
	}
}
