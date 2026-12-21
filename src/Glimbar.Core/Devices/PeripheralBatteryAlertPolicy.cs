using System;
using System.Collections.Generic;

namespace Glimbar.Core.Devices;

/// <summary>One low-battery notice per peripheral per drop below the threshold.</summary>
public sealed class PeripheralBatteryAlertPolicy
{
	public const int LowPercent = 20;

	private const int ResetPercent = 25;

	private readonly HashSet<string> _alerted = new(StringComparer.Ordinal);
	private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

	public bool Observe(string deviceId, int? percent, bool charging)
	{
		if (string.IsNullOrEmpty(deviceId) || !percent.HasValue)
			return false;
		int level = Math.Clamp(percent.Value, 0, 100);
		if (charging || level > ResetPercent)
		{
			_alerted.Remove(deviceId);
			_pending.Remove(deviceId);
			return false;
		}
		if (level > LowPercent)
		{
			_pending.Remove(deviceId);
			return false;
		}
		if (_alerted.Contains(deviceId))
			return false;
		// Dongles often answer with a placeholder 0% while they wake up; require a second low
		// reading before interrupting the user.
		if (_pending.Remove(deviceId))
		{
			_alerted.Add(deviceId);
			return true;
		}
		_pending.Add(deviceId);
		return false;
	}

	public void Forget(string deviceId)
	{
		_alerted.Remove(deviceId);
		_pending.Remove(deviceId);
	}
}
