using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Media.NetEase;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	private sealed class NetEaseArtworkRequest
	{
		public NetEaseArtworkRequest(string url)
		{
			Url = url;
		}

		public string Url { get; }
	}

	private string _neteaseArtworkLoadedUrl = "";
	private string _neteaseArtworkInFlightUrl = "";

	private void OnNeteaseChanged()
	{
		if (_disposed)
		{
			return;
		}
		RefreshSessions();
	}

	private void ResetNeteaseArtworkState()
	{
		lock (_snapshotLock)
		{
			_neteaseArtworkLoadedUrl = "";
			_neteaseArtworkInFlightUrl = "";
		}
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
		bool requestArtwork = false;
		NetEaseArtworkRequest? artworkRequest = null;
		string artworkUrl = "";
		string appId = NetEaseMediaSource.AppId;
		string title = "";
		string artist = "";
		string album = "";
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
				_neteaseArtworkInFlightUrl = "";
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
				title = sampled.Title;
				artist = sampled.Artist;
				album = sampled.Album;
				bool sameTrack = previous.HasSession && previous.AppId == appId &&
					previous.Title == title && previous.Artist == artist && previous.Album == album;
				if (!sameTrack)
				{
					_neteaseArtworkLoadedUrl = "";
					_neteaseArtworkInFlightUrl = "";
				}
				LyricMediaTimeline timeline = new LyricMediaTimeline(
					sampled.Position, sampled.Duration, sampled.SampledAt, sampled.IsPlaying);
				MediaClock clock = new MediaClock(sampled.IsPlaying, timeline, false, true, true);
				clock = ReconcileOptimisticClock(previous, clock, now);
				bool cooldown = Stopwatch.GetTimestamp() < Volatile.Read(ref _artworkRetryNotBefore);
				bool artworkPending = sameTrack && previous.ArtworkPending;
				string url = sampled.ArtworkUrl;
				if (url.Length == 0)
				{
					if (!ArtworkMatches(ArtworkBytes, null))
					{
						StoreArtwork(null, null);
					}
					_neteaseArtworkLoadedUrl = "";
					_neteaseArtworkInFlightUrl = "";
					artworkPending = false;
				}
				else if (_neteaseArtworkLoadedUrl == url)
				{
					artworkPending = false;
				}
				else if (_neteaseArtworkInFlightUrl == url || (cooldown && !refreshArtwork))
				{
					artworkPending = true;
				}
				else
				{
					requestArtwork = true;
					artworkUrl = url;
					artworkPending = true;
					_neteaseArtworkInFlightUrl = url;
					artworkRequest = new NetEaseArtworkRequest(url);
				}
				MediaSnapshot next;
				if (sameTrack)
				{
					next = ApplyClock(previous, clock);
					if (next.ArtworkPending != artworkPending)
					{
						next = next with { ArtworkPending = artworkPending };
					}
				}
				else
				{
					next = new MediaSnapshot(true, clock.IsPlaying, title, artist, appId, clock.Timeline,
						clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious, _artworkVersion, album, artworkPending);
				}
				if (ReferenceEquals(previous, next))
				{
					changed = false;
				}
				else
				{
					Snapshot = next;
					_snapshotSession = null;
					changed = true;
				}
			}
		}
		if (requestArtwork)
		{
			int artworkVersion = Interlocked.Increment(ref _artworkRefreshVersion);
			StartArtworkLoad(artworkRequest!, token => _netease.ReadArtworkAsync(artworkUrl, token),
				appId, title, artist, album, artworkVersion);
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
