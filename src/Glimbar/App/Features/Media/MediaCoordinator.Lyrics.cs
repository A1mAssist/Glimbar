using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Widgets;

namespace Glimbar.App.Features.Media;

internal sealed partial class MediaCoordinator
{
	private (string Title, LyricTimings Timing, int Seconds) _lyricsRequest;
	private string _lyricsRequestKey = "";
	private LyricsDrawerWidget? _lyricsDrawer;
	private string? _lyricsTitle;
	private string _lyricsAlbum = "";
	private volatile bool _trustLyricsSource = true;
	private string _lastLyricsTrack = "";
	private TimeSpan _lastLyricsDuration;

	internal LyricsDrawerWidget? LyricsDrawer => _lyricsDrawer;

	private LyricsDrawerWidget EnsureLyricsDrawer() => _lyricsDrawer ??= CreateLyricsDrawer();

	private LyricsDrawerWidget CreateLyricsDrawer()
	{
		var drawer = new LyricsDrawerWidget(
			() => new LyricsView(_mediaSession.Snapshot, _lyricsService.CurrentLyrics, _settingsStore.Current.ShowLyrics, _trustLyricsSource),
			() => _settingsCoordinator.QueueSettingsEdit(settings => settings with { ShowLyrics = true }),
			fraction => _mediaSession.SeekToFraction(fraction),
			_liquidMorph);
		drawer.SetArtwork(CloneImage(_mediaArtwork));
		drawer.Closed += InvalidateIsland;
		return drawer;
	}

	private void ShowLyricsDrawer()
	{
		IReadOnlyList<IslandWindow> windows = _islandWindows;
		foreach (IslandWindow window in windows)
		{
			window.CloseUntilPointerLeaves();
		}
		EnsureLyricsDrawer().Toggle(windows[0].GetCompactScreenBounds());
	}

	private bool ShouldTrustLyricsSource(MediaSnapshot snapshot, string title)
	{
		if (title == _lyricsTitle && snapshot.Album == _lyricsAlbum)
			return _trustLyricsSource;

		_lyricsTitle = title;
		_lyricsAlbum = snapshot.Album;
		IReadOnlyList<string> browserTitles = MediaSourceDetector.IsBrowserProcess(snapshot.AppId) && snapshot.Album.Trim().Length == 0
			? BrowserMediaTitleReader.GetVisibleBrowserWindowTitles() : Array.Empty<string>();
		_trustLyricsSource = MediaSourceDetector.ShouldTrustPage(snapshot.AppId, snapshot.Album, null, browserTitles);
		return _trustLyricsSource;
	}

	private void UpdateLyricsForMedia(MediaSnapshot snapshot, string title)
	{
		bool enabled = _settingsStore.Current.ShowLyrics && snapshot.HasSession && snapshot.Title.Length > 0;
		var timing = enabled
			? MediaSourceDetector.GetTimingMode(ShouldTrustLyricsSource(snapshot, title), snapshot.Timeline.HasDuration)
			: LyricTimings.None;
		var duration = snapshot.Timeline.Duration;
		if (title == _lastLyricsTrack)
			duration = LyricsDocumentParser.PreferTimestamp(_lastLyricsDuration, duration);
		_lastLyricsTrack = title;
		_lastLyricsDuration = duration;

		bool hasLyrics = false;
		if (enabled)
		{
			int seconds = (int)Math.Round(duration.TotalSeconds);
			if (_lyricsRequest != (title, timing, seconds))
			{
				string suffix = timing switch
				{
					LyricTimings.Any => seconds.ToString(CultureInfo.InvariantCulture),
					LyricTimings.SameTrackOnly => "same" + seconds.ToString(CultureInfo.InvariantCulture),
					_ => "untimed",
				};
				_lyricsRequestKey = title + "|" + suffix;
				_lyricsRequest = (title, timing, seconds);
			}
			// The service owns retry and re-enable behavior even when the key is unchanged.
			_lyricsService.RequestLyrics(_lyricsRequestKey, snapshot.Artist, snapshot.Title, snapshot.Album, duration, timing);
			var lyrics = _lyricsService.CurrentLyrics;
			hasLyrics = lyrics.Key == _lyricsRequestKey && LyricsDocumentParser.IsUsable(lyrics.Sheet);
		}
		bool drawerOpen = _lyricsDrawer?.IsOpen() ?? false;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			var renderer = window.Renderer;
			if (renderer.HasLyrics != hasLyrics || renderer.IsLyricsDrawerOpen != drawerOpen)
				window.NeedsRedraw = true;
			renderer.HasLyrics = hasLyrics;
			renderer.IsLyricsDrawerOpen = drawerOpen;
		}
	}
}
