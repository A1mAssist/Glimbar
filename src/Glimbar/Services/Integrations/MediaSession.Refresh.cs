using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Windows.Media.Control;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	private void LogMediaClock(string reason)
	{
		if (_traceEnabled)
		{
			LyricMediaTimeline timeline = Snapshot.Timeline;
			AppLogger.Log($"Media clock ({reason}): {timeline.GetPosition(DateTimeOffset.UtcNow).TotalSeconds:0.00} s of {timeline.Duration.TotalSeconds:0.00} s, playing={timeline.IsPlaying}, rate={timeline.Rate}");
		}
	}

	private void NormalizeStaleTitleReads()
	{
		int staleReads = Volatile.Read(in _staleTitleReads);
		int normalizedReads = TransitionTimings.NormalizeTabIndex(staleReads);
		if (normalizedReads != staleReads)
		{
			Interlocked.CompareExchange(ref _staleTitleReads, normalizedReads, staleReads);
		}
	}

	private void RefreshSnapshot()
	{
		if (_disposed)
		{
			return;
		}
		if (_neteaseFallbackSelected)
		{
			PublishNeteaseSnapshot(_clock.GetUtcNow());
			return;
		}
		GlobalSystemMediaTransportControlsSession? session = _currentSession;
		if (session is null || !ReferenceEquals(session, _snapshotSession))
		{
			return;
		}
		try
		{
			var sample = ReadMediaClock(session);
			lock (_snapshotLock)
			{
				MediaSnapshot previous = Snapshot;
				if (_disposed || !previous.HasSession || sample.StartedAt < _lastClockRead ||
					!ReferenceEquals(session, _snapshotSession) || !ReferenceEquals(session, _currentSession))
				{
					return;
				}
				MediaClock clock = AcceptMediaClock(sample, !IsOptimisticSkipPending());
				if (previous.Timeline.HasDuration && clock.Timeline.HasDuration && TransitionTimings.HasElapsedEnough(previous.Timeline.Duration, clock.Timeline.Duration))
				{
					int staleReads = Volatile.Read(in _staleTitleReads);
					if (staleReads > 0)
					{
						AppLogger.Log($"Media: a new length ({previous.Timeline.Duration.TotalSeconds:0} s -> {clock.Timeline.Duration.TotalSeconds:0} s) while the player refuses the title ({staleReads} in a row); read again until it answers");
					}
					NormalizeStaleTitleReads();
					ScheduleRefresh(invalidateCurrent: true);
					ScheduleTrackRetries(TransitionTimings.RefreshDelays.Count);
				}
				var next = ApplyClock(previous, clock);
				if (ReferenceEquals(previous, next)) return;
				Snapshot = next;
			}
			LogMediaClock("timeline");
			SnapshotChanged?.Invoke();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Media timeline: " + exception.Message);
		}
	}

	internal static MediaSnapshot ApplyClock(MediaSnapshot previous, MediaClock clock)
	{
		var timeline = previous.Timeline;
		var next = clock.Timeline;
		if (timeline.Position == next.Position && timeline.Duration == next.Duration &&
			timeline.LastUpdated.EqualsExact(next.LastUpdated) && timeline.IsPlaying == next.IsPlaying &&
			timeline.Rate.Equals(next.Rate) && previous.IsPlaying == clock.IsPlaying &&
			previous.CanSeek == clock.CanSeek && previous.CanSkipNext == clock.CanSkipNext &&
			previous.CanSkipPrevious == clock.CanSkipPrevious)
			return previous;
		return new MediaSnapshot(previous.HasSession, clock.IsPlaying, previous.Title, previous.Artist, previous.AppId,
			next, clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, previous.ArtworkVersion, previous.Album,
			previous.ArtworkPending);
	}

	private MediaClock ReconcileOptimisticClock(MediaSnapshot previous, MediaClock clock, DateTimeOffset now)
	{
		bool playerIsPlaying = clock.IsPlaying;
		if (IsOptimisticSkipPending())
		{
			if (ShouldHoldOptimisticSkip(clock.Timeline, previous.Timeline, now))
				clock = HoldOptimisticSkipClock(previous, clock);
			else
				ClearOptimisticSkip();
		}
		if (IsOptimisticPlaybackPending())
		{
			if (playerIsPlaying == _optimisticPlaybackExpected)
			{
				_optimisticPlaybackUntil = 0;
				_optimisticPlaybackRollback = null;
			}
			else
			{
				clock = HoldOptimisticPlaybackClock(previous, clock);
			}
		}
		return clock;
	}

	private long _lastClockRead;
	private readonly record struct ClockSample(long StartedAt, bool IsPlaying, bool CanSeek, bool CanSkipNext,
		bool CanSkipPrevious, TimeSpan Start, TimelineReport? Report);

	// WinRT calls can stall. The snapshot lock also protects immediate user commands.
	private static ClockSample ReadMediaClock(GlobalSystemMediaTransportControlsSession session)
	{
		long startedAt = Stopwatch.GetTimestamp();
		GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo = session.GetPlaybackInfo();
		GlobalSystemMediaTransportControlsSessionTimelineProperties timelineProperties = session.GetTimelineProperties();
		bool isPlaying = playbackInfo is not null && playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
		var controls = playbackInfo?.Controls;
		bool canSeek = controls?.IsPlaybackPositionEnabled ?? false;
		bool canSkipNext = controls?.IsNextEnabled ?? false;
		bool canSkipPrevious = controls?.IsPreviousEnabled ?? false;
		if (timelineProperties is null)
			return new ClockSample(startedAt, isPlaying, canSeek, canSkipNext, canSkipPrevious, default, null);
		TimeSpan start = timelineProperties.StartTime;
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		DateTimeOffset lastUpdatedTime = timelineProperties.LastUpdatedTime;
		DateTimeOffset? reportedAt = lastUpdatedTime.Year < 2000 || lastUpdatedTime > utcNow + _timelineClockTolerance
			? null : lastUpdatedTime;
		TimelineReport report = TimelineReport.Create(timelineProperties.Position, start, timelineProperties.EndTime, reportedAt, isPlaying, playbackInfo?.PlaybackRate ?? 1.0);
		return new ClockSample(startedAt, isPlaying, canSeek, canSkipNext, canSkipPrevious, start, report);
	}

	private MediaClock AcceptMediaClock(in ClockSample sample, bool reuseTimeline)
	{
		var previous = Snapshot;
		if (sample.StartedAt < _lastClockRead)
			return new MediaClock(previous.IsPlaying, previous.Timeline, previous.CanSeek, previous.CanSkipNext, previous.CanSkipPrevious);
		_lastClockRead = sample.StartedAt;
		_timelineStart = sample.Start;
		var timeline = sample.Report is { } report
			? LyricMediaTimeline.ApplyReport(previous.Timeline, reuseTimeline ? _lastTimeline : null, report, DateTimeOffset.UtcNow)
			: LyricMediaTimeline.Empty;
		_lastTimeline = sample.Report;
		var clock = new MediaClock(sample.IsPlaying, timeline, sample.CanSeek, sample.CanSkipNext, sample.CanSkipPrevious);
		return ReconcileOptimisticClock(previous, clock, DateTimeOffset.UtcNow);
	}

	private void ScheduleRefresh(bool refreshArtwork = false, bool invalidateCurrent = false, long propertyEventAt = 0)
	{
		lock (_snapshotLock)
		{
			if (_disposed) return;
			if (_neteaseFallbackSelected)
			{
				ScheduleNeteasePublish();
				return;
			}
			if (invalidateCurrent)
			{
				_propertyEventAt = propertyEventAt;
				Interlocked.Increment(ref _refreshGeneration);
				_ = _refreshStop?.CancelAsync();
			}
			if (refreshArtwork)
			{
				CancelArtworkLoad();
				_artworkRefreshVersion++;
				Volatile.Write(ref _artworkRetryNotBefore, 0);
			}
			_refreshPending = true;
			if (_refreshScheduled != 0) return;
			Volatile.Write(ref _refreshScheduled, 1);
		}
		_ = Task.Run(DrainRefreshesAsync);
	}

	private async Task DrainRefreshesAsync()
	{
		bool pending;
		do
		{
			int generation;
			using var stop = new CancellationTokenSource();
			lock (_snapshotLock)
			{
				_refreshPending = false;
				generation = _refreshGeneration;
				_refreshStop = stop;
			}
			try { await RefreshSnapshotAsync(generation, stop.Token).ConfigureAwait(false); }
			finally
			{
				lock (_snapshotLock)
				{
					_refreshStop = null;
					pending = _refreshPending && !_disposed;
					if (!pending) Volatile.Write(ref _refreshScheduled, 0);
				}
			}
		} while (pending);
	}

	private async Task RefreshSnapshotAsync(int refreshGeneration, CancellationToken token)
	{
		if (_disposed || _neteaseFallbackSelected || token.IsCancellationRequested)
		{
			return;
		}
		try
		{
			GlobalSystemMediaTransportControlsSession? session = _currentSession;
			if (session is null)
			{
				lock (_snapshotLock)
				{
					if (_disposed || _currentSession != null || _neteaseFallbackSelected ||
						!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested)) return;
					foreach (var timer in _trackRetries) timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
					_errorRetry?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
					if (!Snapshot.HasSession) return;
					Snapshot = MediaSnapshot.Empty;
					_snapshotSession = null;
					StoreArtwork(null, null);
				}
				SnapshotChanged?.Invoke();
				return;
			}
			long readAt = _traceEnabled ? Stopwatch.GetTimestamp() : 0;
			GlobalSystemMediaTransportControlsSessionMediaProperties? properties =
				await session.TryGetMediaPropertiesAsync().AsTask(token).WaitAsync(_commandTimeout, token);
			if (_disposed || !ReferenceEquals(session, _currentSession) ||
				!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested)) return;
			string appId = session.SourceAppUserModelId ?? "";
			string title = properties?.Title ?? "";
			string artist = properties?.Artist ?? "";
			string album = properties?.AlbumTitle ?? "";
			var sample = ReadMediaClock(session);
			bool snapshotChanged, resyncTrackWrapper;
			long eventAt;
			lock (_snapshotLock)
			{
				if (_disposed || !ReferenceEquals(session, _currentSession) ||
					!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested))
				{
					return;
				}
				MediaSnapshot previous = Snapshot;
				resyncTrackWrapper = IsTrackIdentityChange(previous, appId, title, artist);
				bool sameTrack = !resyncTrackWrapper && previous.Album == album;
				MediaClock clock = AcceptMediaClock(sample, sameTrack && !IsOptimisticSkipPending());
				_errorRetry?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
				if (!sameTrack) ScheduleRetries();
				bool readArtwork = ShouldReadArtwork(sameTrack, _artworkRefreshVersion, _artworkRefreshSeen,
					Stopwatch.GetTimestamp() < _artworkRetryNotBefore, previous.ArtworkPending, _artworkLoad?.Version);
				if (readArtwork)
					_ = ApplyMetadata(clock, appId, title, artist, album,
						stop => ReadThumbnailBytes(properties?.Thumbnail, stop));
				else
					Snapshot = ApplyClock(previous, clock);
				snapshotChanged = !ReferenceEquals(previous, Snapshot);
				_snapshotSession = session;
				eventAt = _propertyEventAt;
				_propertyEventAt = 0;
			}
			if (snapshotChanged) SnapshotChanged?.Invoke();
			if (eventAt != 0)
				AppLogger.Log($"Media event {refreshGeneration}: queue={Stopwatch.GetElapsedTime(eventAt, readAt).TotalMilliseconds:F2} ms, " +
					$"metadata={Stopwatch.GetElapsedTime(eventAt, sample.StartedAt).TotalMilliseconds:F2} ms, " +
					$"published={Stopwatch.GetElapsedTime(eventAt).TotalMilliseconds:F2} ms, changed={snapshotChanged}");
			Interlocked.Exchange(ref _refreshFailures, 0);
			Volatile.Write(ref _managerUnhealthy, 0);
			LogMediaClock("full");
			int staleReads = Interlocked.Exchange(ref _staleTitleReads, 0);
			if (staleReads >= 3)
			{
				AppLogger.Log($"Media refresh: the player answered after refusing {staleReads} reads ({_lastArtworkTitle})");
			}
			if (resyncTrackWrapper) ScheduleTrackBoundaryResync();
		}
		catch (Exception) when (_disposed || token.IsCancellationRequested)
		{
		}
		catch (TimeoutException)
		{
			MarkRefreshFailure();
			AppLogger.Log("Media refresh: the player did not answer in time; asking again shortly");
			ScheduleErrorRetry(_timelineClockTolerance);
		}
		catch (Exception exception)
		{
			MarkRefreshFailure();
			int staleReads = Interlocked.Increment(ref _staleTitleReads);
			_lastArtworkTitle = $"{exception.GetType().Name} 0x{exception.HResult:X8} {exception.Message}".Trim();
			if (staleReads == 20)
			{
				AppLogger.Log($"Media refresh: the player refused {staleReads} reads in a row ({_lastArtworkTitle}); waiting for its next event");
			}
			if (TransitionTimings.GetTransitionDuration(staleReads) is TimeSpan retryDelay)
			{
				ScheduleErrorRetry(retryDelay);
			}
		}
	}

	internal static bool RefreshResultIsCurrent(int startedGeneration, int currentGeneration, bool cancelled) =>
		!cancelled && startedGeneration == currentGeneration;

	internal static bool ShouldReadArtwork(bool sameTrack, int artworkVersion, int seenVersion, bool coolingDown,
		bool pending = false, int? loadingVersion = null) =>
		!sameTrack || (pending && !loadingVersion.HasValue) || (!coolingDown && artworkVersion != (loadingVersion ?? seenVersion));

	internal static bool IsTrackIdentityChange(MediaSnapshot previous, string appId, string title, string artist) =>
		!previous.HasSession || previous.AppId != appId || previous.Title != title || previous.Artist != artist;

	// The title and transport state are ready even if accessing the player's Thumbnail
	// property blocks or throws. Only a new track needs to hide the previous cover.
	internal Task ApplyMetadata(MediaClock clock, string appId, string title, string artist, string album,
		Func<CancellationToken, Task<byte[]?>> readArtwork)
	{
		lock (_snapshotLock)
		{
			MediaSnapshot previous = Snapshot;
			bool sameTrack = !IsTrackIdentityChange(previous, appId, title, artist) && previous.Album == album;
			Snapshot = sameTrack ? ApplyClock(previous, clock)
				: new MediaSnapshot(true, clock.IsPlaying, title, artist, appId, clock.Timeline,
					clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, _artworkVersion, album, artworkPending: true);
			return StartArtworkLoad(readArtwork);
		}
	}

	private void MarkRefreshFailure()
	{
		if (Interlocked.Increment(ref _refreshFailures) >= _managerFailureLimit)
			Volatile.Write(ref _managerUnhealthy, 1);
	}

	private void ScheduleRetries() => ScheduleTrackRetries(2);

	// Only the newest track needs the 0.8 s and 2.5 s reads. Length changes
	// also get the original 6 s check, even if the title changes in between.
	private void ScheduleTrackRetries(int count)
	{
		lock (_snapshotLock)
		{
			if (_disposed) return;
			for (int i = 0; i < count; i++)
				ArmRetry(ref _trackRetries[i], TransitionTimings.RefreshDelays[i]);
		}
	}

	private void ScheduleErrorRetry(TimeSpan delay)
	{
		lock (_snapshotLock)
		{
			if (!_disposed) ArmRetry(ref _errorRetry, delay);
		}
	}

	private void ArmRetry(ref ITimer? timer, TimeSpan delay)
	{
		if (timer == null)
			timer = _clock.CreateTimer(static state => ((MediaSession)state!).RetryRefresh(), this, delay, Timeout.InfiniteTimeSpan);
		else
			timer.Change(delay, Timeout.InfiniteTimeSpan);
	}

	private void RetryRefresh()
	{
		// Some players publish the cover after the title without another property event.
		// Recheck missing covers on the existing retries, not on each 200 ms metadata poll.
		var snapshot = Snapshot;
		ScheduleRefresh(refreshArtwork: snapshot.HasSession && !snapshot.ArtworkPending && ArtworkBytes is null
			&& Stopwatch.GetTimestamp() >= Volatile.Read(ref _artworkRetryNotBefore));
	}
}
