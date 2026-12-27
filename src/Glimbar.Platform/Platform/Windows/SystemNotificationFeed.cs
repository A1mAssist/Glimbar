using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;

namespace Glimbar.Platform.Windows;

internal readonly record struct SystemNotificationPublication(
	SystemNotificationAccessStatus Access, IReadOnlyList<SystemNotificationRecord>? Records, int Version, int Polls, int SnapshotPoll);

/// <summary>
/// Event hints, safety checks and forced flash reads share one serialized Windows snapshot.
/// </summary>
internal sealed class SystemNotificationFeed : IDisposable
{
	public const double PollIntervalSeconds = 2.0;
	internal const double WatchdogSeconds = 15.0;

	private readonly Func<IReadOnlyList<SystemNotificationRecord>?, Task<SystemNotificationRead>> _read;
	private readonly Func<SystemNotificationRecord, Task<bool>> _remove;
	private readonly Func<Action, Action, Action?>? _subscribe;
	private readonly Lock _gate = new();
	private SystemNotificationPublication _current = new(SystemNotificationAccessStatus.Unspecified, null, 0, 0, 0);
	private bool _inFlight;
	private bool _pollAgain;
	private bool _discardRead;
	private double _nextPollSeconds = double.NegativeInfinity;
	private double _lastRequestSeconds;
	private bool _eventsEnabled;
	private bool _triedSubscription;
	private bool _eventQueued;
	private bool _verified;
	private bool _disposed;
	private Action? _unsubscribe;

	internal event Action? Changed;

	public SystemNotificationFeed() : this(new SystemNotificationReader().ReadSnapshotAsync, SystemNotificationEvents.Subscribe) { }

	internal SystemNotificationFeed(Func<IReadOnlyList<SystemNotificationRecord>?, Task<SystemNotificationRead>> read,
		Func<Action, Action, Action?>? subscribe = null, Func<SystemNotificationRecord, Task<bool>>? remove = null) =>
		(_read, _subscribe, _remove) = (read, subscribe, remove ?? SystemNotificationReader.TryRemoveAsync);

	internal void SetEventsEnabled(bool enabled)
	{
		Action? unsubscribe;
		lock (_gate)
		{
			if (_disposed || enabled == _eventsEnabled) return;
			_eventsEnabled = enabled;
			unsubscribe = DetachLocked();
		}
		Stop(unsubscribe);
	}

	private Action? DetachLocked()
	{
		var stop = _unsubscribe;
		_unsubscribe = null;
		_triedSubscription = _verified = _eventQueued = false;
		_nextPollSeconds = double.NegativeInfinity;
		return stop;
	}

	private static void Stop(Action? unsubscribe)
	{
		try { unsubscribe?.Invoke(); }
		catch (Exception) { } // The WinRT listener may already have been revoked.
	}

	private void OnSignal()
	{
		lock (_gate)
		{
			if (_unsubscribe is null) return;
			if (_inFlight) _eventQueued = _pollAgain = true;
			else StartPollLocked(fromEvent: true);
		}
	}

	private void OnWatchFailed()
	{
		Action? unsubscribe;
		lock (_gate)
		{
			if (_unsubscribe is null) return;
			unsubscribe = DetachLocked();
			_triedSubscription = true;
		}
		Stop(unsubscribe);
		PlatformLog.Log("Windows notifications: event watch stopped; using regular checks");
		Changed?.Invoke();
	}

	// Only the explicit settings UI checks synchronously. Background polls include their own access result.
	public SystemNotificationAccessStatus GetAccessStatus() => SetAccess(SystemNotificationReader.GetAccessStatus());

	public async Task<SystemNotificationAccessStatus> RequestAccessAsync() =>
		SetAccess(await SystemNotificationReader.RequestAccessAsync());

	public Task<bool> RemoveAsync(SystemNotificationRecord record) => _remove(record);

	internal SystemNotificationAccessStatus SetAccess(SystemNotificationAccessStatus status)
	{
		Action? unsubscribe;
		lock (_gate)
		{
			if (status == _current.Access && !(status == SystemNotificationAccessStatus.Unspecified && _inFlight)) return status;
			// An older in-flight read must not undo a settings dialog's permission change.
			_current = _current with { Access = status, Records = null };
			_discardRead = _inFlight;
			_pollAgain = false;
			unsubscribe = DetachLocked();
		}
		Stop(unsubscribe);
		Changed?.Invoke();
		return status;
	}

	// Access, version and completed-poll count must belong to the snapshot used for flash deduplication.
	public SystemNotificationPublication RequestPoll(double nowSeconds, bool force = false)
	{
		lock (_gate)
		{
			_lastRequestSeconds = nowSeconds;
			if (!_disposed && !_inFlight && (force || nowSeconds >= _nextPollSeconds))
			{
				_nextPollSeconds = nowSeconds + (_verified ? WatchdogSeconds : PollIntervalSeconds);
				StartPollLocked();
			}
			return _current;
		}
	}

	// Returns the completion count of a snapshot read that starts after this call, even when a
	// regular poll was already in flight (one extra read is queued behind it).
	public int RequestFreshPoll(double nowSeconds)
	{
		lock (_gate)
		{
			if (_disposed) return _current.Polls;
			_lastRequestSeconds = nowSeconds;
			_nextPollSeconds = nowSeconds + (_verified ? WatchdogSeconds : PollIntervalSeconds);
			if (_inFlight)
			{
				_pollAgain = true;
				return _current.Polls + 2;
			}
			StartPollLocked();
			return _current.Polls + 1;
		}
	}

	private void StartPollLocked(bool fromEvent = false)
	{
		_inFlight = true;
		_ = Task.Run(() => PollAsync(fromEvent));
	}

	private async Task PollAsync(bool fromEvent)
	{
		IReadOnlyList<SystemNotificationRecord>? previous;
		lock (_gate) previous = _current.Records;
		SystemNotificationRead result;
		try { result = await _read(previous).ConfigureAwait(false); }
		catch (Exception) { result = new(SystemNotificationAccessStatus.Unavailable); }
		bool subscribe;
		lock (_gate)
			subscribe = _eventsEnabled && !_disposed && !_discardRead && !_triedSubscription && _subscribe != null
				&& result is { Access: SystemNotificationAccessStatus.Allowed, Records: not null };
		Action? stop = null;
		if (subscribe)
		{
			try { stop = _subscribe!(OnSignal, OnWatchFailed); }
			catch (Exception error)
			{
				PlatformLog.Log($"Windows notifications: event watch unavailable (0x{error.HResult:X8}); using regular checks");
			}
		}
		bool notify = false;
		bool promoted = false;
		lock (_gate)
		{
			_inFlight = false;
			_current = _current with { Polls = _current.Polls + 1 };
			if (!_discardRead && !_disposed)
			{
				if (subscribe && _eventsEnabled)
				{
					_triedSubscription = true;
					_unsubscribe = stop;
					stop = null;
				}
				if (result.Access != SystemNotificationAccessStatus.Allowed && _triedSubscription)
					stop = DetachLocked();
				var records = result.Access == SystemNotificationAccessStatus.Allowed ? result.Records ?? previous : null;
				int version = ReferenceEquals(records, previous) ? _current.Version : _current.Version + 1;
				notify = result.Access != _current.Access || version != _current.Version;
				// A successful registration alone proves nothing. Promote only a signal that actually
				// found a change. A missed update or timeout immediately restores the short fallback.
				if (_unsubscribe != null && (notify || result.Records is null))
				{
					bool confirmed = fromEvent && previous != null && result.Records != null;
					promoted = !_verified && confirmed;
					_verified = confirmed;
					_nextPollSeconds = _lastRequestSeconds + (_verified ? WatchdogSeconds : PollIntervalSeconds);
				}
				int snapshotPoll = result.Records is null ? _current.SnapshotPoll : _current.Polls;
				_current = new(result.Access, records, version, _current.Polls, snapshotPoll);
			}
			_discardRead = false;
			if (_pollAgain && !_disposed)
			{
				_pollAgain = false;
				StartPollLocked(_eventQueued);
				_eventQueued = false;
			}
		}
		Stop(stop);
		if (promoted) PlatformLog.Log("Windows notifications: a signal delivered a changed snapshot; using event-driven updates");
		if (notify) Changed?.Invoke();
	}

	public void Dispose()
	{
		Action? unsubscribe;
		lock (_gate)
		{
			_disposed = true;
			unsubscribe = DetachLocked();
		}
		Stop(unsubscribe);
	}
}
