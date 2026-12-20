using System;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Services.Integrations;
using Xunit;

namespace Glimbar.Tests;

public sealed class MediaSessionRecoveryTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 15, 0, 0, TimeSpan.FromHours(8));

	private static MediaSnapshot Snapshot(bool isPlaying, string title, TimeSpan position, TimeSpan duration) =>
		new(true, isPlaying, title, "Drake", "Spotify.exe",
			new LyricMediaTimeline(position, duration, Now, isPlaying), true, true, true, 1, "More Life");

	[Fact]
	public void MetadataTrackAndTimelineChangesDoNotLookLikeSessionStateDrift()
	{
		var previous = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true)
		};
		var fresh = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, false, true)
		};

		Assert.False(MediaSession.SessionStatesDrift(previous, fresh));
	}

	[Fact]
	public void SessionPlaybackStateChangeStillLooksLikeStateDrift()
	{
		var previous = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true)
		};
		var fresh = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Paused, true, true, true)
		};

		Assert.True(MediaSession.SessionStatesDrift(previous, fresh));
	}

	[Fact]
	public void AddedOrRemovedSessionStillLooksLikeStateDrift()
	{
		var previous = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true)
		};
		var fresh = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true),
			new SessionFacts("Chrome.exe", PlaybackState.Playing, true, true, true)
		};

		Assert.True(MediaSession.SessionStatesDrift(previous, fresh));
	}

	[Fact]
	public void SnapshotPlaybackMismatchRequiresRecovery()
	{
		var fresh = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true)
		};

		Assert.True(MediaSession.SnapshotStateDrifts(fresh, Snapshot(false, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297))));
	}

	[Fact]
	public void MatchingSnapshotPlaybackStateDoesNotRequireRecovery()
	{
		var fresh = new[]
		{
			new SessionFacts("Spotify.exe", PlaybackState.Playing, true, true, true)
		};

		Assert.False(MediaSession.SnapshotStateDrifts(fresh, Snapshot(true, "Hotline Bling", TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(221))));
	}

	[Fact]
	public void TimelineUpdatesKeepArtworkPendingUntilCoverArrives()
	{
		LyricMediaTimeline timeline = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(200), Now, true);
		var snapshot = new MediaSnapshot(true, true, "Passionfruit", "Drake", "Spotify.exe", timeline,
			true, true, true, 3, "More Life", artworkPending: true);
		MediaSession.MediaClock clock = new(true, timeline, true, true, true);

		MediaSnapshot next = MediaSession.ApplyClock(snapshot, clock);

		Assert.True(next.ArtworkPending);
		Assert.Equal(3, next.ArtworkVersion);
	}

	[Fact]
	public void RecoveryIsDeferredWhileRefreshIsPendingOrStartedLater()
	{
		Assert.False(MediaSession.RecoveryBasisChanged(4, 4, refreshPending: false, refreshScheduled: 0));
		Assert.True(MediaSession.RecoveryBasisChanged(4, 4, refreshPending: true, refreshScheduled: 0));
		Assert.True(MediaSession.RecoveryBasisChanged(4, 4, refreshPending: false, refreshScheduled: 1));
		Assert.True(MediaSession.RecoveryBasisChanged(4, 5, refreshPending: false, refreshScheduled: 0));
	}
}
