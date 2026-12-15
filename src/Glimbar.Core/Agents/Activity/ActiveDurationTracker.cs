using System;

namespace Glimbar.Core.Agents.Activity;

public sealed class ActiveDurationTracker
{
	private const double _idleGraceSeconds = 3.0;

	private double _activeSince;

	private double _lastActiveAt;

	private bool _isActiveNow;

	public bool IsSessionActive { get; private set; }

	public TimeSpan? LastActiveDuration { get; private set; }

	public bool IsActiveNow => _isActiveNow;

	public void Observe(bool isActive, double nowSeconds)
	{
		_isActiveNow = isActive;
		if (isActive)
		{
			if (!IsSessionActive)
			{
				IsSessionActive = true;
				_activeSince = nowSeconds;
				LastActiveDuration = null;
			}
			_lastActiveAt = nowSeconds;
		}
		else if (IsSessionActive && !(nowSeconds - _lastActiveAt < 3.0))
		{
			IsSessionActive = false;
			LastActiveDuration = (TimeSpan?)TimeSpan.FromSeconds(Math.Max(0.0, _lastActiveAt - _activeSince));
		}
	}

	public TimeSpan GetActiveDuration(double nowSeconds)
	{
		if (!IsSessionActive)
		{
			return TimeSpan.Zero;
		}
		return TimeSpan.FromSeconds(Math.Max(0.0, nowSeconds - _activeSince));
	}

	public static string FormatDuration(TimeSpan duration)
	{
		if (duration < TimeSpan.Zero)
		{
			duration = TimeSpan.Zero;
		}
		if (!(duration.TotalHours >= 1.0))
		{
			return $"{duration.Minutes}:{duration.Seconds:00}";
		}
		return $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}";
	}
}
