using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Media.NetEase;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	private string _neteaseArtworkLoadedUrl = "";

	private void OnNeteaseChanged()
	{
		if (_disposed)
		{
			return;
		}
		RefreshSessions();
	}

	private void ScheduleNeteasePublish()
	{
		_ = Task.Run(() =>
		{
			if (_disposed || !_neteaseFallbackSelected)
			{
				return;
			}
			try
			{
				PublishNeteaseSnapshot(_clock.GetUtcNow(), refreshArtwork: true);
			}
			catch (Exception exception)
			{
				AppLogger.Log("NetEase refresh: " + exception.Message);
			}
		});
	}

	private void PublishNeteaseSnapshot(DateTimeOffset now, bool refreshArtwork = false)
	{
		NetEasePlaybackSnapshot? sampled = _netease.GetSnapshot(now);
		bool changed = false;
		lock (_snapshotLock)
		{
			if (_disposed || !_neteaseFallbackSelected)
			{
				return;
			}
			MediaSnapshot previous = Snapshot;
			if (sampled is null)
			{
				_neteaseArtworkLoadedUrl = "";
				CancelArtworkLoad();
				if (!previous.HasSession)
				{
					return;
				}
				Snapshot = MediaSnapshot.Empty;
				_snapshotSession = null;
				if (!ArtworkMatches(ArtworkBytes, null))
				{
					StoreArtwork(null, null);
				}
				changed = true;
			}
			else
			{
				string appId = NetEaseMediaSource.AppId;
				string title = sampled.Title;
				string artist = sampled.Artist;
				string album = sampled.Album;
				bool sameTrack = !IsTrackIdentityChange(previous, appId, title, artist) && previous.Album == album;
				if (!sameTrack)
				{
					_neteaseArtworkLoadedUrl = "";
					CancelArtworkLoad();
				}
				LyricMediaTimeline timeline = new LyricMediaTimeline(
					sampled.Position, sampled.Duration, sampled.SampledAt, sampled.IsPlaying);
				MediaClock clock = new MediaClock(sampled.IsPlaying, timeline, false, true, true);
				clock = ReconcileOptimisticClock(previous, clock, now);
				string url = sampled.ArtworkUrl;
				if (_artworkLoad != null && _artworkLoad.NetEaseUrl != url) CancelArtworkLoad();
				if (url.Length == 0)
				{
					if (!ArtworkMatches(ArtworkBytes, null))
					{
						StoreArtwork(null, null);
					}
					_neteaseArtworkLoadedUrl = "";
				}
				bool artworkPending = _neteaseArtworkLoadedUrl != url;
				MediaSnapshot next;
				if (sameTrack)
				{
					next = ApplyClock(previous, clock);
					if (next.ArtworkPending != artworkPending || next.ArtworkVersion != _artworkVersion)
					{
						next = next with { ArtworkPending = artworkPending, ArtworkVersion = _artworkVersion };
					}
				}
				else
				{
					next = new MediaSnapshot(true, clock.IsPlaying, title, artist, appId, clock.Timeline,
						clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, _artworkVersion, album, artworkPending);
				}
				Snapshot = next;
				_snapshotSession = null;
				changed = !ReferenceEquals(previous, next);
				if (artworkPending && _artworkLoad is null &&
					(!sameTrack || refreshArtwork || Stopwatch.GetTimestamp() >= _artworkRetryNotBefore))
				{
					_ = StartArtworkLoad(token => _netease.ReadArtworkAsync(url, token), url);
				}
			}
		}
		if (changed)
		{
			SnapshotChanged?.Invoke();
		}
	}

	private void SkipNeteaseTrack(bool next)
	{
		int version = BeginOptimisticSkip();
		Action? refused = version == 0 ? null : () => RestoreTimelineAfterRefusedSkip(version);
		Action? accepted = version == 0 ? null : () => ExtendOptimisticSkip(version);
		RunNeteaseCommand(next ? NetEaseMediaCommand.Next : NetEaseMediaCommand.Previous, refused, accepted);
	}

	private void RunNeteaseCommand(NetEaseMediaCommand command, Action? refused, Action? accepted)
	{
		_ = Task.Run(async () =>
		{
			bool sent;
			try
			{
				sent = _netease.SendCommand(command);
			}
			catch (Exception exception)
			{
				AppLogger.Log("NetEase command: " + exception.Message);
				refused?.Invoke();
				return;
			}
			if (!sent)
			{
				refused?.Invoke();
				return;
			}
			accepted?.Invoke();
			try
			{
				await Task.Delay(1750).ConfigureAwait(false);
				if (!_disposed && _neteaseFallbackSelected)
				{
					PublishNeteaseSnapshot(_clock.GetUtcNow());
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("NetEase refresh after command: " + exception.Message);
			}
		});
	}
}
