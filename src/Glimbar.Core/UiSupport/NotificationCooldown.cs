using System;

namespace Glimbar.Core.UiSupport;

public sealed class NotificationCooldown
{
	private const long _initialDelayMs = 2000L;

	private const long _maxDelayMs = 60000L;

	private long _lastShownAt = -4611686018427387904L;

	private long _currentDelay = 2000L;

	public void Reset()
	{
		_currentDelay = 2000L;
	}

	public bool TryShow(long now)
	{
		if (now - _lastShownAt < _currentDelay)
		{
			return false;
		}
		_lastShownAt = now;
		_currentDelay = Math.Min(_currentDelay * 2, 60000L);
		return true;
	}
}
