using System;
using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

public enum TaskbarFlashDecision
{
	Ignore,
	PublishNow,
	WaitForToast
}

public sealed record TaskbarFlashSource(nint Window, uint ProcessId);

// A toast may appear before the flash. Its click action and the deduplicator share only this identity.
public sealed class TaskbarFlashMatch
{
	public TaskbarFlashSource? Source { get; internal set; }
}

public readonly record struct PendingFlashAlert(TaskbarFlashApp App, string? Hint, TaskbarFlashSource? Source = null);

/// <summary>
/// A mirrored Windows toast carries real message content, so it takes precedence over the
/// content-free taskbar flash alert. The coordinator holds a flash only while it forces a fresh
/// Windows notification read; a matching toast cancels it, otherwise the flash is published.
/// </summary>
public sealed class TaskbarFlashDeduplicator
{
	public const double ToastCoincidenceSeconds = 3.0;

	private readonly Dictionary<TaskbarFlashApp, (double StartedAt, PendingFlashAlert Alert)> _pending = new();
	private readonly Dictionary<TaskbarFlashApp, (double At, TaskbarFlashMatch? Match)> _lastToast = new();

	public TaskbarFlashDecision FlashObserved(TaskbarFlashApp app, string? hint, double nowSeconds, bool toastMirrorActive,
		TaskbarFlashSource? source = null)
	{
		if (app == TaskbarFlashApp.None)
			return TaskbarFlashDecision.Ignore;
		if (!toastMirrorActive)
		{
			_pending.Remove(app);
			return TaskbarFlashDecision.PublishNow;
		}
		if (_lastToast.TryGetValue(app, out var toast) && nowSeconds - toast.At <= ToastCoincidenceSeconds)
		{
			_pending.Remove(app);
			if (toast.Match != null) toast.Match.Source ??= source;
			return TaskbarFlashDecision.Ignore;
		}
		_pending[app] = (nowSeconds, new(app, hint, source));
		return TaskbarFlashDecision.WaitForToast;
	}

	// Keep the originating window on the richer toast whichever signal arrived first.
	public bool ToastObserved(TaskbarFlashApp app, double nowSeconds, TaskbarFlashMatch? match = null)
	{
		if (app == TaskbarFlashApp.None)
			return false;
		_lastToast[app] = (nowSeconds, match);
		if (!_pending.Remove(app, out var pending)) return false;
		if (match != null) match.Source ??= pending.Alert.Source;
		return true;
	}

	public IReadOnlyList<PendingFlashAlert> TakePending()
	{
		if (_pending.Count == 0)
			return Array.Empty<PendingFlashAlert>();
		var pending = new List<PendingFlashAlert>(_pending.Count);
		foreach (var value in _pending.Values)
			pending.Add(value.Alert);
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
			expired.Add(pair.Value.Alert);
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
		_lastToast.Clear();
	}
}
