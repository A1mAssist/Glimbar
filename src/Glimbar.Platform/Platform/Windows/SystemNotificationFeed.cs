using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;

namespace Glimbar.Platform.Windows;

internal readonly record struct SystemNotificationPublication(
	SystemNotificationAccessStatus Access, IReadOnlyList<SystemNotificationRecord>? Records, int Version, int Polls, int SnapshotPoll);

/// <summary>
/// One shared poller for Windows toasts. The island mirror, the Win10 bell and the Win10 card all read
/// this snapshot instead of calling UserNotificationListener on their own schedules.
/// </summary>
internal sealed class SystemNotificationFeed
{
	public const double PollIntervalSeconds = 2.0;

	private readonly Func<IReadOnlyList<SystemNotificationRecord>?, Task<SystemNotificationRead>> _read;
	private readonly Lock _gate = new();
	private SystemNotificationPublication _current = new(SystemNotificationAccessStatus.Unspecified, null, 0, 0, 0);
	private bool _inFlight;
	private bool _pollAgain;
	private bool _discardRead;
	private double _nextPollSeconds = double.NegativeInfinity;

	public SystemNotificationFeed() : this(new SystemNotificationReader().ReadSnapshotAsync) { }

	internal SystemNotificationFeed(Func<IReadOnlyList<SystemNotificationRecord>?, Task<SystemNotificationRead>> read) => _read = read;

	// Only the explicit settings UI checks synchronously. Background polls include their own access result.
	public SystemNotificationAccessStatus GetAccessStatus() => SetAccess(SystemNotificationReader.GetAccessStatus());

	public async Task<SystemNotificationAccessStatus> RequestAccessAsync() =>
		SetAccess(await SystemNotificationReader.RequestAccessAsync());

	public Task<bool> RemoveAsync(uint id) => SystemNotificationReader.TryRemoveAsync(id);

	internal SystemNotificationAccessStatus SetAccess(SystemNotificationAccessStatus status)
	{
		lock (_gate)
		{
			if (status == _current.Access) return status;
			// An older in-flight read must not undo a settings dialog's permission change.
			_current = _current with { Access = status, Records = null };
			_discardRead = _inFlight;
			_nextPollSeconds = double.NegativeInfinity;
			return status;
		}
	}

	// Access, version and completed-poll count must belong to the snapshot used for flash deduplication.
	public SystemNotificationPublication RequestPoll(double nowSeconds, bool force = false)
	{
		lock (_gate)
		{
			if (!_inFlight && (force || nowSeconds >= _nextPollSeconds))
			{
				_nextPollSeconds = nowSeconds + PollIntervalSeconds;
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
			_nextPollSeconds = nowSeconds + PollIntervalSeconds;
			if (_inFlight)
			{
				_pollAgain = true;
				return _current.Polls + 2;
			}
			StartPollLocked();
			return _current.Polls + 1;
		}
	}

	private void StartPollLocked()
	{
		_inFlight = true;
		_ = Task.Run(PollAsync);
	}

	private async Task PollAsync()
	{
		IReadOnlyList<SystemNotificationRecord>? previous;
		lock (_gate) previous = _current.Records;
		SystemNotificationRead result;
		try { result = await _read(previous).ConfigureAwait(false); }
		catch (Exception) { result = new(SystemNotificationAccessStatus.Unavailable); }
		lock (_gate)
		{
			_inFlight = false;
			_current = _current with { Polls = _current.Polls + 1 };
			if (!_discardRead)
			{
				var records = result.Access == SystemNotificationAccessStatus.Allowed ? result.Records ?? previous : null;
				int version = ReferenceEquals(records, previous) ? _current.Version : _current.Version + 1;
				int snapshotPoll = result.Records is null ? _current.SnapshotPoll : _current.Polls;
				_current = new(result.Access, records, version, _current.Polls, snapshotPoll);
			}
			_discardRead = false;
			if (_pollAgain)
			{
				_pollAgain = false;
				StartPollLocked();
			}
		}
	}
}
