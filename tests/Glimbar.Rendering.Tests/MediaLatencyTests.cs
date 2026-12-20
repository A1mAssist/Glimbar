using Glimbar.Core.Media.Lyrics;
using Glimbar.Rendering.Painters;
using Glimbar.Services.Integrations;
using Xunit;

namespace Glimbar.Tests;

public sealed class MediaLatencyTests
{
	[Fact]
	public void OnlyLatestUncancelledRefreshMayPublish()
	{
		Assert.True(MediaSession.RefreshResultIsCurrent(7, 7, cancelled: false));
		Assert.False(MediaSession.RefreshResultIsCurrent(7, 8, cancelled: false));
		Assert.False(MediaSession.RefreshResultIsCurrent(7, 7, cancelled: true));
	}

	[Theory]
	[InlineData(true, 0, false, 0, true)]
	[InlineData(false, 0, false, 0, false)]
	[InlineData(true, 1, false, 0, false)]
	[InlineData(true, 0, true, 0, false)]
	[InlineData(true, 0, false, 1, false)]
	public void CurrentSessionPollSkipsWhileRefreshOrBackoffIsActive(
		bool hasSession, int scheduled, bool pending, int failures, bool expected)
	{
		Assert.Equal(expected, MediaSession.CanPollCurrentSession(hasSession, scheduled, pending, failures));
	}

	[Theory]
	[InlineData(false, 2, 2, true, true)]
	[InlineData(true, 2, 2, false, false)]
	[InlineData(true, 2, 1, true, false)]
	[InlineData(true, 2, 1, false, true)]
	public void ArtworkRetryWaitsForCooldownUnlessTrackChanges(
		bool sameTrack, int artworkVersion, int seenVersion, bool coolingDown, bool expected)
	{
		Assert.Equal(expected, MediaSession.ShouldReadArtwork(sameTrack, artworkVersion, seenVersion, coolingDown));
	}

	[Fact]
	public void WrapperResyncTriggersOnlyWhenTheDisplayedTrackIdentityChanges()
	{
		var previous = new MediaSnapshot(true, true, "Song", "Artist", "Spotify.exe",
			default, true, true, true, 1, "Album");

		Assert.False(MediaSession.IsTrackIdentityChange(previous, "Spotify.exe", "Song", "Artist"));
		Assert.True(MediaSession.IsTrackIdentityChange(previous, "Spotify.exe", "Next", "Artist"));
		Assert.True(MediaSession.IsTrackIdentityChange(previous, "Spotify.exe", "Song", "Other"));
		Assert.True(MediaSession.IsTrackIdentityChange(MediaSnapshot.Empty, "Spotify.exe", "Song", "Artist"));
	}

	[Fact]
	public void SkipResetsTheTimelineImmediatelyWithoutDroppingTrackMetadata()
	{
		DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.FromHours(8));
		LyricMediaTimeline timeline = new(TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(241), now.AddSeconds(-2), true);
		var previous = new MediaSnapshot(true, true, "Song", "Artist", "Spotify.exe",
			timeline, true, true, true, 4, "Album");

		MediaSnapshot reset = MediaSession.ResetTimelineForSkip(previous, now);

		Assert.Equal(TimeSpan.Zero, reset.Timeline.Position);
		Assert.Equal(now, reset.Timeline.LastUpdated);
		Assert.Equal(timeline.Duration, reset.Timeline.Duration);
		Assert.Equal("Song", reset.Title);
		Assert.Equal("Artist", reset.Artist);
		Assert.Equal(4, reset.ArtworkVersion);
	}

	[Fact]
	public void PendingSkipKeepsTheOptimisticTimelineWhileControlsCanStillUpdate()
	{
		DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.FromHours(8));
		LyricMediaTimeline optimistic = new(TimeSpan.Zero, TimeSpan.FromSeconds(241), now, true);
		var previous = new MediaSnapshot(true, true, "Song", "Artist", "Spotify.exe",
			optimistic, true, true, true, 4, "Album");
		MediaSession.MediaClock oldPlayerClock = new(false,
			new LyricMediaTimeline(TimeSpan.FromSeconds(84), TimeSpan.FromSeconds(241), now, false),
			true, false, false);

		MediaSession.MediaClock held = MediaSession.HoldOptimisticSkipClock(previous, oldPlayerClock);

		Assert.Equal(optimistic, held.Timeline);
		Assert.True(held.IsPlaying);
		Assert.False(held.CanSkipNext);
		Assert.False(held.CanSkipPrevious);
	}

	[Fact]
	public void PendingPlaybackKeepsTheOptimisticStateWhileControlsCanStillUpdate()
	{
		DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.FromHours(8));
		LyricMediaTimeline paused = new(TimeSpan.FromSeconds(42), TimeSpan.FromSeconds(241), now, false);
		var previous = new MediaSnapshot(true, false, "Song", "Artist", "Spotify.exe",
			paused, true, true, false, 4, "Album");
		MediaSession.MediaClock playerClock = new(true,
			new LyricMediaTimeline(TimeSpan.FromSeconds(42), TimeSpan.FromSeconds(241), now, true),
			true, false, true);

		MediaSession.MediaClock held = MediaSession.HoldOptimisticPlaybackClock(previous, playerClock);

		Assert.False(held.IsPlaying);
		Assert.Equal(paused, held.Timeline);
		Assert.True(held.CanSeek);
		Assert.False(held.CanSkipNext);
		Assert.True(held.CanSkipPrevious);
	}

	[Theory]
	[InlineData(0.2, 0, 0.3, 241, false)]
	[InlineData(0.8, 0, 0.3, 241, false)]
	[InlineData(0.81, 0, 0.3, 241, true)]
	[InlineData(0.2, 2, 0.3, 241, true)]
	[InlineData(50, 0, 0.3, 241, true)]
	[InlineData(0.2, 0, 0.3, 0, true)]
	[InlineData(0, 0, 0, 241, false)]
	public void PendingSkipHoldsAnyTimelineAheadOfTheLocalZeroBasedClock(
		double freshSeconds, double reportAgeSeconds, double elapsedSeconds, double durationSeconds, bool expectedHold)
	{
		DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.FromHours(8));
		var optimistic = new LyricMediaTimeline(TimeSpan.Zero, TimeSpan.FromSeconds(241),
			now.AddSeconds(-elapsedSeconds), true);
		var fresh = new LyricMediaTimeline(TimeSpan.FromSeconds(freshSeconds),
			TimeSpan.FromSeconds(durationSeconds), now.AddSeconds(-reportAgeSeconds), true);

		Assert.Equal(expectedHold, MediaSession.ShouldHoldOptimisticSkip(
			fresh, optimistic, now));
	}

	[Theory]
	[InlineData(true, false, 1.0, true)]
	[InlineData(true, true, 0.1, false)]
	[InlineData(true, true, 0.5, true)]
	[InlineData(false, true, 1.0, false)]
	public void VisualizerSnapsOnlyWhenPlaybackStartsAfterAGap(
		bool playing, bool wasPlaying, double elapsedSeconds, bool expected)
	{
		Assert.Equal(expected, MediaPainter.ShouldSnapVisualizer(
			playing, wasPlaying, nowSeconds: 10.0, lastDrawSeconds: 10.0 - elapsedSeconds));
	}
}
