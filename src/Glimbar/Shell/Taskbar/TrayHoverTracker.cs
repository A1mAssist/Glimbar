using System;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct TrayHoverTransition(
	string? LeaveId, SKRectI LeaveBounds, int LeaveX, int LeaveY,
	string? EnterId, SKRectI EnterBounds, int EnterX, int EnterY,
	string? MoveId, SKRectI MoveBounds, int MoveX, int MoveY);

internal sealed class TrayHoverTracker
{
	public const long MoveThrottleMilliseconds = 50L;

	private string? _activeId;
	private SKRectI _activeBounds;
	private int _lastX;
	private int _lastY;
	private long _lastMoveTick;

	public string? ActiveId => _activeId;

	public TrayHoverTransition Update(string? iconId, SKRectI bounds, int cursorX, int cursorY, long nowTick)
	{
		if (string.IsNullOrWhiteSpace(iconId))
		{
			iconId = null;
		}
		TrayHoverTransition transition = default;
		if (_activeId != null && !string.Equals(_activeId, iconId, StringComparison.Ordinal))
		{
			transition = transition with { LeaveId = _activeId, LeaveBounds = _activeBounds, LeaveX = _lastX, LeaveY = _lastY };
			_activeId = null;
		}
		if (iconId == null)
		{
			return transition;
		}
		if (_activeId == null)
		{
			_activeId = iconId;
			_activeBounds = bounds;
			_lastX = cursorX;
			_lastY = cursorY;
			_lastMoveTick = nowTick;
			transition = transition with { EnterId = iconId, EnterBounds = bounds, EnterX = cursorX, EnterY = cursorY };
		}
		else
		{
			_activeBounds = bounds;
			// Dock magnification changes the icon's bounds without moving the pointer.
			// Re-sending WM_MOUSEMOVE for those animation frames resets the hover timer
			// in legacy tray programs (including QQ), so only real pointer motion moves.
			if ((_lastX != cursorX || _lastY != cursorY)
				&& nowTick - _lastMoveTick >= MoveThrottleMilliseconds)
			{
				_lastX = cursorX;
				_lastY = cursorY;
				_lastMoveTick = nowTick;
				transition = transition with { MoveId = iconId, MoveBounds = bounds, MoveX = cursorX, MoveY = cursorY };
			}
		}
		return transition;
	}

	public TrayHoverTransition Reset() => Update(null, default, 0, 0, 0);
}
