using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;

namespace Glimbar.Platform.Windows;

/// <summary>
/// One shared poller for Windows toasts. The island mirror, the Win10 bell and the Win10 card all read
/// this snapshot instead of calling UserNotificationListener on their own schedules.
/// </summary>
internal sealed class SystemNotificationFeed
{
	public const double PollIntervalSeconds = 2.0;

	private readonly SystemNotificationReader _reader = new();
	private readonly Lock _gate = new();
	private volatile IReadOnlyList<SystemNotificationRecord> _snapshot = [];
	private volatile bool _hasSnapshot;
	private int _version;
	private bool _inFlight;
	private bool _pollAgain;
	private int _completedPolls;
	private double _nextPollSeconds = double.NegativeInfinity;

	public int Version => Volatile.Read(ref _version);

	public bool HasSnapshot => _hasSnapshot;

	public IReadOnlyList<SystemNotificationRecord> Snapshot => _snapshot;

	// Snapshot, version and completed-poll count must come from the same publication, so callers can
	// tell whether a forced read is included in the snapshot they are about to apply.
	public (IReadOnlyList<SystemNotificationRecord> Records, int Version, int Polls) ReadSnapshot()
	{
		lock (_gate)
			return (_snapshot, Volatile.Read(ref _version), _completedPolls);
	}

	public SystemNotificationAccessStatus GetAccessStatus() => _reader.GetAccessStatus();

	public Task<SystemNotificationAccessStatus> RequestAccessAsync() => _reader.RequestAccessAsync();

	public Task<bool> RemoveAsync(uint id) => _reader.TryRemoveAsync(id);

	public void RequestPoll(double nowSeconds, bool force = false)
	{
		lock (_gate)
		{
			if (_inFlight)
				return;
			if (!force && nowSeconds < _nextPollSeconds)
				return;
			_nextPollSeconds = nowSeconds + PollIntervalSeconds;
			_inFlight = true;
		}
		StartPoll();
	}

	// Returns the completion count of a snapshot read that starts after this call, even when a
	// regular poll was already in flight (one extra read is queued behind it).
	public int RequestFreshPoll(double nowSeconds)
	{
		bool start;
		int target;
		lock (_gate)
		{
			_nextPollSeconds = nowSeconds + PollIntervalSeconds;
			if (_inFlight)
			{
				_pollAgain = true;
				target = _completedPolls + 2;
				start = false;
			}
			else
			{
				_inFlight = true;
				target = _completedPolls + 1;
				start = true;
			}
		}
		if (start)
			StartPoll();
		return target;
	}

	private void StartPoll()
	{
		_ = Task.Run(async () =>
		{
			IReadOnlyList<SystemNotificationRecord>? snapshot = null;
			try
			{
				snapshot = await _reader.ReadSnapshotAsync().ConfigureAwait(false);
			}
			catch (Exception)
			{
			}
			bool again;
			lock (_gate)
			{
				_inFlight = false;
				Interlocked.Increment(ref _completedPolls);
				if (snapshot is not null && (!_hasSnapshot || !_snapshot.SequenceEqual(snapshot)))
				{
					_snapshot = snapshot;
					_hasSnapshot = true;
					Interlocked.Increment(ref _version);
				}
				again = _pollAgain;
				if (again)
				{
					_pollAgain = false;
					_inFlight = true;
				}
			}
			if (again)
				StartPoll();
		});
	}

	public void Reset()
	{
		lock (_gate)
		{
			_snapshot = [];
			_hasSnapshot = false;
		}
	}
}
