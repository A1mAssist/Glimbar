using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

/// <summary>Rising-edge detection for taskbar flash states with a per-app cooldown.</summary>
public sealed class TaskbarFlashNoticeRules
{
	public const double CooldownSeconds = 8.0;

	private readonly Dictionary<TaskbarFlashApp, double> _lastFiredAt = new();
	private readonly HashSet<TaskbarFlashApp> _flashing = [];

	// Taskbar state path: one notice per 0 -> 1 edge; the edge is re-armed once the button stops flashing.
	public IReadOnlyList<TaskbarFlashApp> Observe(IReadOnlyList<TaskbarFlashApp> flashingApps, double nowSeconds)
	{
		var current = new HashSet<TaskbarFlashApp>();
		var fired = new List<TaskbarFlashApp>();
		foreach (TaskbarFlashApp app in flashingApps)
		{
			if (app == TaskbarFlashApp.None || !current.Add(app))
				continue;
			if (_flashing.Contains(app) || !TryFire(app, nowSeconds))
				continue;
			fired.Add(app);
		}
		_flashing.Clear();
		foreach (TaskbarFlashApp app in current)
			_flashing.Add(app);
		return fired;
	}

	// Shell hook path: HSHELL_FLASH is already an edge, so only the cooldown guards against repeats.
	public bool ObserveHook(TaskbarFlashApp app, double nowSeconds)
	{
		if (app == TaskbarFlashApp.None)
			return false;
		return TryFire(app, nowSeconds);
	}

	private bool TryFire(TaskbarFlashApp app, double nowSeconds)
	{
		if (_lastFiredAt.TryGetValue(app, out double last) && nowSeconds - last < CooldownSeconds)
			return false;
		_lastFiredAt[app] = nowSeconds;
		return true;
	}
}
