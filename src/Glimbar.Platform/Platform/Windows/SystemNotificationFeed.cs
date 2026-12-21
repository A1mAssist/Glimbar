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
	private double _nextPollSeconds = double.NegativeInfinity;

	public int Version => Volatile.Read(ref _version);

	public bool HasSnapshot => _hasSnapshot;

	public IReadOnlyList<SystemNotificationRecord> Snapshot => _snapshot;

	// Snapshot and version must come from the same publication; reading them separately can pair an old list with a new version.
	public (IReadOnlyList<SystemNotificationRecord> Records, int Version) ReadSnapshot()
	{
		lock (_gate)
			return (_snapshot, Volatile.Read(ref _version));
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
			lock (_gate)
			{
				_inFlight = false;
				if (snapshot is null)
					return;
				if (_hasSnapshot && _snapshot.SequenceEqual(snapshot))
					return;
				_snapshot = snapshot;
				_hasSnapshot = true;
				Interlocked.Increment(ref _version);
			}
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
