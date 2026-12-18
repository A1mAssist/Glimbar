using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Activities;
using Glimbar.Core.Media;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Widgets;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly AudioSpectrumMonitor _audioSpectrumMonitor = new AudioSpectrumMonitor();

	private LyricsDrawerWidget LyricsDrawerWidget => _lyricsDrawer ??= CreateLyricsDrawer();

	private LyricsDrawerWidget CreateLyricsDrawer()
	{
		var drawer = new LyricsDrawerWidget(
			() => new LyricsView(_mediaSession.Snapshot, _lyricsService.CurrentLyrics, _settings.ShowLyrics, _trustLyricsSource),
			() =>
			{
				_pendingSettingsUpdates.Enqueue(settings => settings with { ShowLyrics = true });
				InvalidateIsland();
			},
			fraction => _mediaSession.SeekToFraction(fraction));
		drawer.SetArtwork(CloneImage(_mediaArtwork));
		drawer.Closed += InvalidateIsland;
		return drawer;
	}

	internal static SKImage? CloneImage(SKImage? image)
	{
		if (image == null)
		{
			return null;
		}
		try
		{
			using SKBitmap bitmap = SKBitmap.FromImage(image);
			if (bitmap is null) return null;
			bitmap.SetImmutable();
			return SKImage.FromBitmap(bitmap);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Lyrics artwork: " + exception.Message);
			return null;
		}
	}

	private void ShowLyricsDrawer()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			window.CloseUntilPointerLeaves();
		}
		LyricsDrawerWidget.Toggle(IslandWindow.GetCompactScreenBounds());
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

	private (string Title, LyricTimings Timing, int Seconds) _lyricsRequest;
	private string _lyricsRequestKey = "";

	private void UpdateLyricsForMedia(MediaSnapshot snapshot, string title)
	{
		bool enabled = _settings.ShowLyrics && snapshot.HasSession && snapshot.Title.Length > 0;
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
		foreach (var window in _islandWindows)
		{
			var renderer = window.Renderer;
			if (renderer.HasLyrics != hasLyrics || renderer.IsLyricsDrawerOpen != drawerOpen)
				window.NeedsRedraw = true;
			renderer.HasLyrics = hasLyrics;
			renderer.IsLyricsDrawerOpen = drawerOpen;
		}
	}

	// Only bridge gaps between real media sessions. A clean launch starts on the idle face.
	internal struct MediaPresence
	{
		private bool _connected;
		private double _keepUntil;

		internal bool Update(bool hasSession, double now)
		{
			if (_connected && !hasSession) _keepUntil = now + 3;
			_connected = hasSession;
			return hasSession || now < _keepUntil;
		}
	}

	private void TickMediaSession()
	{
		MediaSnapshot snapshot = _mediaSession.Snapshot;
		double nowSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		bool available = _mediaPresence.Update(snapshot.HasSession, nowSeconds);
		foreach (var window in _islandWindows)
		{
			bool playing = snapshot.HasSession && snapshot.IsPlaying;
			if (window.PanelController.IsMediaPlaying != playing)
			{
				window.PanelController.SetMediaPlaying(playing);
				window.NeedsRedraw = true;
			}
			if (window.PanelController.HasMediaSession == available) continue;
			window.PanelController.SetMediaSessionAvailable(available);
			window.NeedsRedraw = true;
		}
		UpdateIdleMediaState(snapshot, nowSeconds);
		if (!ReferenceEquals(snapshot, _lastMediaSnapshot))
		{
			var previous = _lastMediaSnapshot;
			if (previous is null || previous.AppId != snapshot.AppId || previous.Title != snapshot.Title || previous.Artist != snapshot.Artist)
				_mediaTrackKey = $"{snapshot.AppId}|{snapshot.Title}|{snapshot.Artist}";
			_lastMediaSnapshot = snapshot;
		}
		string trackKey = _mediaTrackKey;
		if (trackKey != _lastMediaTitle)
		{
			if (_lastMediaTitle.Length > 0 && snapshot.HasSession)
			{
				foreach (IslandWindow window in _islandWindows)
				{
					if (window.PanelController.Mode == IslandMode.Compact
						&& window.PanelController.PrimaryActivity == IslandActivity.Media)
					{
						window.PanelController.Pulse();
					}
				}
			}
			_lastMediaTitle = trackKey;
			_redraw.Request();
		}
		try
		{
			UpdateLyricsForMedia(snapshot, trackKey);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Lyrics sync: " + exception);
		}
		if (_mediaSession.TryTakeUpdatedArtwork(ref _mediaArtworkVersion, out SKImage? artwork))
		{
			// Taskbars draw synchronously on this thread and share one extras object. Drop
			// the borrowed reference even if rebuilding a bar fails during the next pass.
			if (_taskbarScene is { } scene) scene.Extras.Artwork = null;
			foreach (var secondary in _taskbarScenesByOverlay.Values) secondary.Extras.Artwork = null;
			_mediaArtwork?.Dispose();
			_mediaArtwork = artwork;
			_lyricsDrawer?.SetArtwork(CloneImage(artwork));
			_redraw.Request();
		}
	}

	private void TickMediaAudio(double nowSeconds)
	{
		bool mediaPanelVisible = HasOpenMediaPanel();
		bool compactVisualizerVisible = false;
		foreach (IslandWindow window in _islandWindows)
		{
			compactVisualizerVisible |= !window.IsHidden && !window.PanelController.ReduceMotion
				&& window.PanelController.Mode == IslandMode.Compact
				&& window.PanelController.PrimaryActivity == IslandActivity.Media;
		}
		MediaSnapshot media = _mediaSession.Snapshot;
		bool spectrumActive = compactVisualizerVisible && !_focus.IsActive() && media.HasSession && media.IsPlaying;
		_audioSpectrumMonitor.Update(spectrumActive);
		Span<float> spectrum = stackalloc float[AudioSpectrumMonitor.BandCount];
		bool hasSpectrum = spectrumActive && _audioSpectrumMonitor.TryCopyBands(spectrum);
		try
		{
			_musicSessionMonitor.UpdateSource(media.HasSession ? media.AppId : "",
				mediaPanelVisible, nowSeconds, wantPeak: compactVisualizerVisible && !hasSpectrum);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Music app: " + exception.Message);
		}
		VolumeSnapshot audioVolume = _audioOutputService.VolumeSnapshot;
		if (mediaPanelVisible && audioVolume != _lastAudioOutputVolume)
		{
			_musicVolumeVisibleUntil = Math.Max(_musicVolumeVisibleUntil, nowSeconds + 0.9);
		}
		_lastAudioOutputVolume = audioVolume;
		float musicPeak = compactVisualizerVisible ? _musicSessionMonitor.Peak : 0f;
		MusicVolume musicVolume = new MusicVolume(true, audioVolume.Level, audioVolume.Muted, _musicVolumeVisibleUntil);
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.Renderer.MusicVolume != musicVolume)
			{
				window.Renderer.MusicVolume = musicVolume;
				if (mediaPanelVisible)
				{
					window.NeedsRedraw = true;
				}
			}
			if (compactVisualizerVisible && window.Renderer.MediaLevel != musicPeak)
			{
				window.Renderer.MediaLevel = musicPeak;
				window.NeedsRedraw = true;
			}
			window.Renderer.MediaMeterAvailable = _musicSessionMonitor.Available;
			if (hasSpectrum)
				window.Renderer.SetMediaSpectrum(spectrum);
			else
				window.Renderer.ClearMediaSpectrum();
			window.Renderer.MediaSourceIcon = (DisableSourceBadge ? null : _musicSessionMonitor.SourceIcon);
			SKPoint? pointer = window.GetExpandedPointer();
			if (pointer != window.Renderer.Pointer)
			{
				window.Renderer.Pointer = pointer;
				window.NeedsRedraw = true;
			}
		}
		_globalHotkeyService.SetDeleteHotkeyEnabled(_notifications.GetHoveredNotice() is not null);
	}
}
