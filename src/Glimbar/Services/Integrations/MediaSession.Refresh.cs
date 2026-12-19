using System;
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
				MediaClock clock = ReadMediaClock(session, true);
				if (previous.Timeline.HasDuration && clock.Timeline.HasDuration && TransitionTimings.HasElapsedEnough(previous.Timeline.Duration, clock.Timeline.Duration))
				{
					int staleReads = Volatile.Read(in _staleTitleReads);
					if (staleReads > 0)
					{
						AppLogger.Log($"Media: a new length ({previous.Timeline.Duration.TotalSeconds:0} s -> {clock.Timeline.Duration.TotalSeconds:0} s) while the player refuses the title ({staleReads} in a row); read again until it answers");
					}
					NormalizeStaleTitleReads();
					ScheduleRefresh();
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
			next, clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, previous.ArtworkVersion, previous.Album);
	}

	private MediaClock ReadMediaClock(GlobalSystemMediaTransportControlsSession session, bool reuseTimeline)
	{
		GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo = session.GetPlaybackInfo();
		GlobalSystemMediaTransportControlsSessionTimelineProperties timelineProperties = session.GetTimelineProperties();
		bool isPlaying = playbackInfo is not null && playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
		bool canSeek = playbackInfo?.Controls.IsPlaybackPositionEnabled ?? false;
		bool canSkipNext = playbackInfo?.Controls.IsNextEnabled ?? false;
		bool canSkipPrevious = playbackInfo?.Controls.IsPreviousEnabled ?? false;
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
		TimelineReport timelineReport = TimelineReport.Create(timelineProperties.Position, timelineProperties.StartTime, timelineProperties.EndTime, reportedAt, isPlaying, playbackInfo?.PlaybackRate ?? 1.0);
		LyricMediaTimeline timeline = LyricMediaTimeline.ApplyReport(Snapshot.Timeline, reuseTimeline ? _lastTimeline : ((TimelineReport?)null), timelineReport, utcNow);
		_lastTimeline = timelineReport;
		return new MediaClock(isPlaying, timeline, canSeek, canSkipNext, canSkipPrevious);
	}

	private void ScheduleRefresh()
	{
		if (_disposed)
		{
			return;
		}
		_refreshPending = true;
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
					await RefreshSnapshotAsync();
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

	private async Task RefreshSnapshotAsync()
	{
		SKImage? decoded = null;
		try
		{
			GlobalSystemMediaTransportControlsSession? session = _currentSession;
			if (session is null)
			{
				lock (_snapshotLock)
				{
					if (_disposed || _currentSession != null) return;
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
			GlobalSystemMediaTransportControlsSessionMediaProperties? properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(_commandTimeout);
			if (_disposed || !ReferenceEquals(session, _currentSession)) return;
			string appId = session.SourceAppUserModelId ?? "";
			string title = properties?.Title ?? "";
			string artist = properties?.Artist ?? "";
			string album = properties?.AlbumTitle ?? "";
			bool textChanged;
			lock (_snapshotLock)
			{
				if (_disposed || !ReferenceEquals(session, _currentSession))
				{
					return;
				}
				bool sameTrack = Snapshot.HasSession && Snapshot.AppId == appId &&
					Snapshot.Title == title && Snapshot.Artist == artist && Snapshot.Album == album;
				MediaClock clock = ReadMediaClock(session, sameTrack);
				_errorRetry?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
				if (!sameTrack)
				{
					ScheduleRetries();
				}
				var previous = Snapshot;
				Snapshot = sameTrack && previous.AppId == appId && previous.Album == album
					? ApplyClock(previous, clock)
					: new MediaSnapshot(true, clock.IsPlaying, title, artist, appId, clock.Timeline, clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, _artworkVersion, album);
				textChanged = !ReferenceEquals(previous, Snapshot);
				_snapshotSession = session;
			}
			// The player has already switched by the time its properties arrive. Publish the new
			// title and clock now instead of waiting for the cover below: the flip animation is
			// anchored to the first frame that sees a changed snapshot.
			if (textChanged) SnapshotChanged?.Invoke();
			LogMediaClock("text");

			IRandomAccessStreamReference? thumbnail = properties?.Thumbnail;
			byte[]? artwork = thumbnail is null ? null : await ReadThumbnailBytes(thumbnail);
			if (_disposed || !ReferenceEquals(session, _currentSession)) return;
			artwork = VideoThumbnailExtractor.GetOrRequestThumbnail(appId, title, artwork, ScheduleRefresh) ?? artwork;
			// Only this single refresh worker publishes bytes. Decode outside the lock;
			// a player switch or shutdown may still discard the result before publication.
			bool artworkChanged = !ArtworkMatches(ArtworkBytes, artwork);
			if (artworkChanged && artwork != null) decoded = DecodeThumbnail(artwork);
			bool artworkPublished = false;
			lock (_snapshotLock)
			{
				if (_disposed || !ReferenceEquals(session, _currentSession))
				{
					return;
				}
				if (artworkChanged)
				{
					StoreArtwork(decoded, artwork);
					decoded = null;
					Snapshot = Snapshot with { ArtworkVersion = _artworkVersion };
					artworkPublished = true;
				}
			}
			if (artworkPublished) SnapshotChanged?.Invoke();
			LogMediaClock("artwork");
			int staleReads = Interlocked.Exchange(ref _staleTitleReads, 0);
			if (staleReads >= 3)
			{
				AppLogger.Log($"Media refresh: the player answered after refusing {staleReads} reads ({_lastArtworkTitle})");
			}
		}
		catch (TimeoutException)
		{
			AppLogger.Log("Media refresh: the player did not answer in time; asking again shortly");
			ScheduleErrorRetry(_timelineClockTolerance);
		}
		catch (Exception exception)
		{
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
		finally
		{
			decoded?.Dispose();
		}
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
			timer = _clock.CreateTimer(static state => ((MediaSession)state!).ScheduleRefresh(), this, delay, Timeout.InfiniteTimeSpan);
		else
			timer.Change(delay, Timeout.InfiniteTimeSpan);
	}
}
