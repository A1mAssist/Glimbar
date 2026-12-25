using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Windows.Media.Control;
using Windows.Storage.Streams;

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
		if (session is null)
		{
			return;
		}
		try
		{
			lock (_snapshotLock)
			{
				MediaSnapshot previous = Snapshot;
				if (_disposed || !previous.HasSession || !ReferenceEquals(session, _snapshotSession) || !ReferenceEquals(session, _currentSession))
				{
					return;
				}
				MediaClock clock = ReadMediaClock(session, !IsOptimisticSkipPending());
				clock = ReconcileOptimisticClock(previous, clock, DateTimeOffset.UtcNow);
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

	private MediaClock ReadMediaClock(GlobalSystemMediaTransportControlsSession session, bool reuseTimeline)
	{
		GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo = session.GetPlaybackInfo();
		GlobalSystemMediaTransportControlsSessionTimelineProperties timelineProperties = session.GetTimelineProperties();
		bool isPlaying = playbackInfo is not null && playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
		var controls = playbackInfo?.Controls;
		bool canSeek = controls?.IsPlaybackPositionEnabled ?? false;
		bool canSkipNext = controls?.IsNextEnabled ?? false;
		bool canSkipPrevious = controls?.IsPreviousEnabled ?? false;
		if (timelineProperties is null)
		{
			_lastTimeline = null;
			return new MediaClock(isPlaying, LyricMediaTimeline.Empty, canSeek, canSkipNext, canSkipPrevious);
		}
		_timelineStart = timelineProperties.StartTime;
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		DateTimeOffset lastUpdatedTime = timelineProperties.LastUpdatedTime;
		DateTimeOffset? reportedAt = lastUpdatedTime.Year < 2000 || lastUpdatedTime > utcNow + _timelineClockTolerance
			? null : lastUpdatedTime;
		TimelineReport timelineReport = TimelineReport.Create(timelineProperties.Position, _timelineStart, timelineProperties.EndTime, reportedAt, isPlaying, playbackInfo?.PlaybackRate ?? 1.0);
		LyricMediaTimeline timeline = LyricMediaTimeline.ApplyReport(Snapshot.Timeline, reuseTimeline ? _lastTimeline : ((TimelineReport?)null), timelineReport, utcNow);
		_lastTimeline = timelineReport;
		return new MediaClock(isPlaying, timeline, canSeek, canSkipNext, canSkipPrevious);
	}

	private void ScheduleRefresh(bool refreshArtwork = false, bool invalidateCurrent = false)
	{
		if (_disposed)
		{
			return;
		}
		if (_neteaseFallbackSelected)
		{
			ScheduleNeteasePublish();
			return;
		}
		if (invalidateCurrent) Interlocked.Increment(ref _refreshGeneration);
		if (refreshArtwork)
		{
			Interlocked.Increment(ref _artworkRefreshVersion);
			Volatile.Write(ref _artworkRetryNotBefore, 0);
		}
		_refreshPending = true;
		if (invalidateCurrent)
		{
			lock (_refreshGate)
			{
				_refreshStop?.Cancel();
			}
		}
		if (Interlocked.CompareExchange(ref _refreshScheduled, 1, 0) != 0)
		{
			return;
		}
		Task.Run(async () =>
		{
			try
			{
				while (_refreshPending && !_disposed)
				{
					_refreshPending = false;
					using var stop = new CancellationTokenSource();
					lock (_refreshGate)
					{
						_refreshStop = stop;
					}
					try
					{
						await RefreshSnapshotAsync(stop.Token);
					}
					finally
					{
						lock (_refreshGate)
						{
							if (ReferenceEquals(_refreshStop, stop))
								_refreshStop = null;
						}
					}
				}
			}
			finally
			{
				Interlocked.Exchange(ref _refreshScheduled, 0);
				if (_refreshPending && !_disposed)
				{
					ScheduleRefresh();
				}
			}
		});
	}

	private async Task RefreshSnapshotAsync(CancellationToken token)
	{
		int refreshGeneration = Volatile.Read(ref _refreshGeneration);
		if (_neteaseFallbackSelected)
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
			GlobalSystemMediaTransportControlsSessionMediaProperties? properties =
				await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(_commandTimeout, token);
			if (_disposed || !ReferenceEquals(session, _currentSession) ||
				!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested)) return;
			string appId = session.SourceAppUserModelId ?? "";
			string title = properties?.Title ?? "";
			string artist = properties?.Artist ?? "";
			string album = properties?.AlbumTitle ?? "";
			int artworkRefreshVersion = Volatile.Read(ref _artworkRefreshVersion);
			// Metadata refreshes run serially. Fetch the WinRT reference only when needed,
			// outside the lock used for immediate transport controls and clock updates.
			MediaSnapshot basis = Snapshot;
			bool resyncTrackWrapper = IsTrackIdentityChange(basis, appId, title, artist);
			bool sameTrack = !resyncTrackWrapper && basis.Album == album;
			int? loadingVersion = basis.ArtworkPending && ReferenceEquals(session, Volatile.Read(ref _artworkLoadOwner))
				? Volatile.Read(ref _artworkLoadVersion) : null;
			bool readArtwork = ShouldReadArtwork(sameTrack, artworkRefreshVersion, Volatile.Read(ref _artworkRefreshSeen),
				Stopwatch.GetTimestamp() < Volatile.Read(ref _artworkRetryNotBefore), basis.ArtworkPending, loadingVersion);
			IRandomAccessStreamReference? thumbnail = readArtwork ? properties?.Thumbnail : null;
			bool snapshotChanged;
			lock (_snapshotLock)
			{
				if (_disposed || !ReferenceEquals(session, _currentSession) ||
					!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested))
				{
					return;
				}
				MediaSnapshot previous = Snapshot;
				MediaClock clock = ReadMediaClock(session, sameTrack && !IsOptimisticSkipPending());
				clock = ReconcileOptimisticClock(previous, clock, DateTimeOffset.UtcNow);
				if (_disposed || !ReferenceEquals(session, _currentSession) ||
					!RefreshResultIsCurrent(refreshGeneration, Volatile.Read(ref _refreshGeneration), token.IsCancellationRequested))
				{
					return;
				}
				_errorRetry?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
				if (!sameTrack)
				{
					ScheduleRetries();
				}
				if (readArtwork && thumbnail is null)
				{
					if (!ArtworkMatches(ArtworkBytes, null)) StoreArtwork(null, null);
					Volatile.Write(ref _artworkRefreshSeen, artworkRefreshVersion);
				}
				Snapshot = sameTrack && !readArtwork
					? ApplyClock(previous, clock)
					: new MediaSnapshot(true, clock.IsPlaying, title, artist, appId, clock.Timeline,
						clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, _artworkVersion, album, thumbnail is not null);
				snapshotChanged = !ReferenceEquals(previous, Snapshot);
				_snapshotSession = session;
			}
			Interlocked.Exchange(ref _refreshFailures, 0);
			Volatile.Write(ref _managerUnhealthy, 0);
			LogMediaClock("full");
			int staleReads = Interlocked.Exchange(ref _staleTitleReads, 0);
			if (staleReads >= 3)
			{
				AppLogger.Log($"Media refresh: the player answered after refusing {staleReads} reads ({_lastArtworkTitle})");
			}
			if (thumbnail is not null)
			{
				StartArtworkLoad(session, thumbnail, appId, title, artist, album, artworkRefreshVersion);
			}
			if (resyncTrackWrapper) ScheduleTrackBoundaryResync();
			if (snapshotChanged) SnapshotChanged?.Invoke();
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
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

	private void StartArtworkLoad(
		GlobalSystemMediaTransportControlsSession session,
		IRandomAccessStreamReference thumbnail,
		string appId,
		string title,
		string artist,
		string album,
		int artworkRefreshVersion)
	{
		StartArtworkLoad((object)session, token => ReadThumbnailBytes(thumbnail, token),
			appId, title, artist, album, artworkRefreshVersion);
	}

	private void StartArtworkLoad(
		object owner,
		Func<CancellationToken, Task<byte[]?>> readArtwork,
		string appId,
		string title,
		string artist,
		string album,
		int artworkRefreshVersion)
	{
		CancellationTokenSource stop;
		lock (_artworkLoadLock)
		{
			if (_disposed) return;
			if (_artworkLoadRunning && _artworkLoadVersion == artworkRefreshVersion &&
				ReferenceEquals(_artworkLoadOwner, owner) &&
				_artworkLoadAppId == appId && _artworkLoadTitle == title &&
				_artworkLoadArtist == artist && _artworkLoadAlbum == album)
			{
				return;
			}
			_artworkLoadStop?.Cancel();
			stop = new CancellationTokenSource();
			_artworkLoadStop = stop;
			_artworkLoadVersion = artworkRefreshVersion;
			_artworkLoadOwner = owner;
			_artworkLoadRunning = true;
			_artworkLoadAppId = appId;
			_artworkLoadTitle = title;
			_artworkLoadArtist = artist;
			_artworkLoadAlbum = album;
		}
		_ = Task.Run(async () =>
		{
			SKImage? decoded = null;
			bool snapshotUpdated = false;
			bool notify = false;
			try
			{
				byte[]? artwork = await readArtwork(stop.Token).ConfigureAwait(false);
				if (stop.IsCancellationRequested || _disposed) return;
				lock (_snapshotLock)
				{
					if (!IsArtworkOwnerCurrent(owner)) return;
				}
				if (artwork is not null)
				{
					artwork = VideoThumbnailExtractor.GetOrRequestThumbnail(appId, title, artwork,
						() => ScheduleRefresh(refreshArtwork: true)) ?? artwork;
					bool artworkChanged;
					lock (_artworkLock)
					{
						artworkChanged = !ArtworkMatches(_artworkBytes, artwork);
					}
					if (artworkChanged) decoded = DecodeThumbnail(artwork);
					lock (_snapshotLock)
					{
						if (!ArtworkTargetCurrent(owner, appId, title, artist, album, stop)) return;
						if (artworkChanged)
						{
							StoreArtwork(decoded, artwork);
							decoded = null;
						}
						Snapshot = Snapshot with { ArtworkVersion = _artworkVersion, ArtworkPending = false };
						Volatile.Write(ref _artworkRefreshSeen, artworkRefreshVersion);
						if (owner is NetEaseArtworkRequest netEaseRequest)
						{
							_neteaseArtworkLoadedUrl = netEaseRequest.Url;
							if (_neteaseArtworkInFlightUrl == netEaseRequest.Url)
							{
								_neteaseArtworkInFlightUrl = "";
							}
						}
						snapshotUpdated = true;
					}
				}
				else
				{
					lock (_snapshotLock)
					{
						if (!ArtworkTargetCurrent(owner, appId, title, artist, album, stop)) return;
						if (!ArtworkMatches(ArtworkBytes, null)) StoreArtwork(null, null);
						Snapshot = Snapshot with { ArtworkVersion = _artworkVersion, ArtworkPending = false };
						ClearNeteaseArtworkRequest(owner);
						snapshotUpdated = true;
					}
					Volatile.Write(ref _artworkRetryNotBefore,
						Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * TransitionTimings.RefreshDelays[0].TotalSeconds));
					ScheduleErrorRetry(TransitionTimings.RefreshDelays[0]);
				}
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				if (_disposed) return;
				AppLogger.Log("Thumbnail refresh failed: " + exception.Message);
				lock (_snapshotLock)
				{
					if (!ArtworkTargetCurrent(owner, appId, title, artist, album, stop)) return;
					if (!ArtworkMatches(ArtworkBytes, null)) StoreArtwork(null, null);
					Snapshot = Snapshot with { ArtworkVersion = _artworkVersion, ArtworkPending = false };
					ClearNeteaseArtworkRequest(owner);
					snapshotUpdated = true;
				}
				Volatile.Write(ref _artworkRetryNotBefore,
					Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * TransitionTimings.RefreshDelays[0].TotalSeconds));
				ScheduleErrorRetry(TransitionTimings.RefreshDelays[0]);
			}
			finally
			{
				decoded?.Dispose();
				notify = snapshotUpdated && !stop.IsCancellationRequested && !_disposed;
				lock (_artworkLoadLock)
				{
					if (ReferenceEquals(_artworkLoadStop, stop))
					{
						_artworkLoadStop = null;
						_artworkLoadOwner = null;
						_artworkLoadRunning = false;
						_artworkLoadAppId = "";
						_artworkLoadTitle = "";
						_artworkLoadArtist = "";
						_artworkLoadAlbum = "";
					}
				}
				stop.Dispose();
			}
			if (notify)
			{
				try
				{
					SnapshotChanged?.Invoke();
				}
				catch (Exception exception)
				{
					AppLogger.Log("Media artwork notification: " + exception.Message);
				}
			}
		});
	}

	private bool ArtworkTargetCurrent(
		object owner,
		string appId,
		string title,
		string artist,
		string album,
		CancellationTokenSource stop) =>
		!_disposed && !stop.IsCancellationRequested && IsArtworkOwnerCurrent(owner) &&
		Snapshot.HasSession && Snapshot.AppId == appId && Snapshot.Title == title &&
		Snapshot.Artist == artist && Snapshot.Album == album;

	private bool IsArtworkOwnerCurrent(object owner)
	{
		if (owner is GlobalSystemMediaTransportControlsSession session)
		{
			return !_neteaseFallbackSelected && ReferenceEquals(session, _currentSession);
		}
		if (owner is NetEaseArtworkRequest netEaseRequest)
		{
			return _neteaseFallbackSelected && _neteaseArtworkInFlightUrl == netEaseRequest.Url;
		}
		return false;
	}

	private void ClearNeteaseArtworkRequest(object owner)
	{
		if (owner is NetEaseArtworkRequest netEaseRequest && _neteaseArtworkInFlightUrl == netEaseRequest.Url)
		{
			_neteaseArtworkInFlightUrl = "";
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
