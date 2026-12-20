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

	private static bool Drifts(
		MediaSnapshot snapshot,
		PlaybackState state = PlaybackState.Playing,
		string? title = "Passionfruit",
		string? artist = "Drake",
		string? album = "More Life",
		TimeSpan? position = null,
		TimeSpan? duration = null,
		DateTimeOffset? updated = null) =>
		MediaSession.SessionDataDrifts(
			new SessionFacts("Spotify.exe", state, true, true, true),
			title, artist, album, true,
			TimeSpan.Zero,
			duration ?? TimeSpan.FromSeconds(297),
			position ?? TimeSpan.FromSeconds(19),
			updated ?? Now.AddSeconds(1),
			snapshot);

	[Fact]
	public void MatchingPlayingSessionDoesNotDrift()
	{
		MediaSnapshot snapshot = Snapshot(true, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297));

		Assert.False(Drifts(snapshot, updated: Now));
	}

	[Fact]
	public void PlayingSessionRecoversPausedSnapshot()
	{
		MediaSnapshot snapshot = Snapshot(false, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297));

		Assert.True(Drifts(snapshot));
	}

	[Fact]
	public void PausedSessionRecoversPlayingSnapshot()
	{
		MediaSnapshot snapshot = Snapshot(true, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297));

		Assert.True(Drifts(snapshot, state: PlaybackState.Paused));
	}

	[Fact]
	public void ChangedTrackRequiresRecovery()
	{
		MediaSnapshot snapshot = Snapshot(true, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297));

		Assert.True(Drifts(snapshot, title: "Hotline Bling"));
	}

	[Fact]
	public void TimelineDriftBeyondOneSecondRequiresRecovery()
	{
		MediaSnapshot snapshot = Snapshot(true, "Passionfruit", TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(297));

		Assert.True(Drifts(snapshot, position: TimeSpan.FromSeconds(25), updated: Now.AddSeconds(4)));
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
