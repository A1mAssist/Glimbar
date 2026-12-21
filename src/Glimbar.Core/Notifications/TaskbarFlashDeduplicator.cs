using System;
using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

public enum TaskbarFlashDecision
{
	Ignore,
	PublishNow,
	WaitForToast
}

public readonly record struct PendingFlashAlert(TaskbarFlashApp App, string? Hint);

/// <summary>
/// A mirrored Windows toast carries real message content, so it takes precedence over the
/// content-free taskbar flash alert. The coordinator holds a flash only while it forces a fresh
/// Windows notification read; a matching toast cancels it, otherwise the flash is published.
/// </summary>
public sealed class TaskbarFlashDeduplicator
{
	public const double ToastCoincidenceSeconds = 3.0;

	private readonly Dictionary<TaskbarFlashApp, (double StartedAt, string? Hint)> _pending = new();
	private readonly Dictionary<TaskbarFlashApp, double> _lastToastAt = new();

	public TaskbarFlashDecision FlashObserved(TaskbarFlashApp app, string? hint, double nowSeconds, bool toastMirrorActive)
	{
		if (app == TaskbarFlashApp.None)
			return TaskbarFlashDecision.Ignore;
		if (!toastMirrorActive)
		{
			_pending.Remove(app);
			return TaskbarFlashDecision.PublishNow;
		}
		if (_lastToastAt.TryGetValue(app, out double lastToast) && nowSeconds - lastToast <= ToastCoincidenceSeconds)
		{
			_pending.Remove(app);
			return TaskbarFlashDecision.Ignore;
		}
		_pending[app] = (nowSeconds, hint);
		return TaskbarFlashDecision.WaitForToast;
	}

	public bool ToastObserved(TaskbarFlashApp app, double nowSeconds)
	{
		if (app == TaskbarFlashApp.None)
			return false;
		_lastToastAt[app] = nowSeconds;
		return _pending.Remove(app);
	}

	public IReadOnlyList<PendingFlashAlert> TakePending()
	{
		if (_pending.Count == 0)
			return Array.Empty<PendingFlashAlert>();
		var pending = new List<PendingFlashAlert>(_pending.Count);
		foreach (var pair in _pending)
			pending.Add(new PendingFlashAlert(pair.Key, pair.Value.Hint));
		_pending.Clear();
		return pending;
	}

	public IReadOnlyList<PendingFlashAlert> TakeExpired(double nowSeconds, double maxWaitSeconds)
	{
		List<PendingFlashAlert>? expired = null;
		foreach (var pair in _pending)
		{
			if (nowSeconds - pair.Value.StartedAt < maxWaitSeconds)
				continue;
			expired ??= [];
			expired.Add(new PendingFlashAlert(pair.Key, pair.Value.Hint));
		}
		if (expired is null)
			return Array.Empty<PendingFlashAlert>();
		foreach (PendingFlashAlert alert in expired)
			_pending.Remove(alert.App);
		return expired;
	}

	public void ClearPending() => _pending.Clear();

	public void Reset()
	{
		_pending.Clear();
		_lastToastAt.Clear();
	}
}
