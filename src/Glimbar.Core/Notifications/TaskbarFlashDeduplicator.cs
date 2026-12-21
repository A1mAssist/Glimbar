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
/// content-free taskbar flash alert. A flash is held briefly because Windows notifications are
/// polled; a matching toast cancels it, otherwise the flash alert is published as a fallback.
/// </summary>
public sealed class TaskbarFlashDeduplicator
{
	public const double ToastGraceSeconds = 3.0;

	private readonly Dictionary<TaskbarFlashApp, (double DueAt, string? Hint)> _pending = new();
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
		if (_lastToastAt.TryGetValue(app, out double lastToast) && nowSeconds - lastToast <= ToastGraceSeconds)
		{
			_pending.Remove(app);
			return TaskbarFlashDecision.Ignore;
		}
		_pending[app] = (nowSeconds + ToastGraceSeconds, hint);
		return TaskbarFlashDecision.WaitForToast;
	}

	public bool ToastObserved(TaskbarFlashApp app, double nowSeconds)
	{
		if (app == TaskbarFlashApp.None)
			return false;
		_lastToastAt[app] = nowSeconds;
		return _pending.Remove(app);
	}

	public IReadOnlyList<PendingFlashAlert> TakeDue(double nowSeconds)
	{
		List<PendingFlashAlert>? due = null;
		foreach (var pair in _pending)
		{
			if (pair.Value.DueAt > nowSeconds)
				continue;
			due ??= [];
			due.Add(new PendingFlashAlert(pair.Key, pair.Value.Hint));
		}
		if (due is null)
			return Array.Empty<PendingFlashAlert>();
		foreach (PendingFlashAlert alert in due)
			_pending.Remove(alert.App);
		return due;
	}

	public void ClearPending() => _pending.Clear();

	public void Reset()
	{
		_pending.Clear();
		_lastToastAt.Clear();
	}
}
