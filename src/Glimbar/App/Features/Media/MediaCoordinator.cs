using System;
using System.Collections.Generic;
using Glimbar.Core.Activities;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Media;

internal sealed partial class MediaCoordinator : IDisposable
{
	private static readonly bool DisableSourceBadge = Environment.GetEnvironmentVariable("GLIMBAR_NO_SOURCE_BADGE") == "1";

	private readonly Func<AppSettings> _settings;
	private readonly Func<double> _elapsedSeconds;
	private readonly Func<IReadOnlyList<IslandWindow>> _windows;
	private readonly LiquidMorphService _liquidMorph;
	private readonly Action _requestRedraw;
	private readonly Action _invalidateIsland;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action<MediaSnapshot, double> _updateIdleMediaState;
	private readonly Action _clearTaskbarArtwork;
	private readonly Func<bool> _hasOpenMediaPanel;
	private readonly Func<bool> _focusActive;
	private readonly Func<VolumeSnapshot> _audioVolume;
	private readonly Action _queueMuteToggle;
	private readonly Action _scheduleSettledRedraw;
	private readonly Func<bool> _hasHoveredNotice;
	private readonly Action<bool> _setDeleteHotkeyEnabled;

	private readonly MediaSession _mediaSession = new MediaSession();
	private readonly LyricsService _lyricsService = new LyricsService();
	private readonly MusicSessionMonitor _musicSessionMonitor = new MusicSessionMonitor();
	private readonly AudioSpectrumMonitor _audioSpectrumMonitor = new AudioSpectrumMonitor();

	private SKImage? _mediaArtwork;
	private int _mediaArtworkVersion;
	private double _musicVolumeVisibleUntil = double.NegativeInfinity;
	private VolumeSnapshot _lastAudioOutputVolume = new(-1f, false);
	private string _lastMediaTitle = "";
	private MediaPresence _mediaPresence;
	private MediaSnapshot? _lastMediaSnapshot;
	private string _mediaTrackKey = "";

	internal MediaCoordinator(
		Func<AppSettings> settings,
		Func<double> elapsedSeconds,
		Func<IReadOnlyList<IslandWindow>> windows,
		LiquidMorphService liquidMorph,
		Action requestRedraw,
		Action invalidateIsland,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action<MediaSnapshot, double> updateIdleMediaState,
		Action clearTaskbarArtwork,
		Func<bool> hasOpenMediaPanel,
		Func<bool> focusActive,
		Func<VolumeSnapshot> audioVolume,
		Action queueMuteToggle,
		Action scheduleSettledRedraw,
		Func<bool> hasHoveredNotice,
		Action<bool> setDeleteHotkeyEnabled)
	{
		_settings = settings;
		_elapsedSeconds = elapsedSeconds;
		_windows = windows;
		_liquidMorph = liquidMorph;
		_requestRedraw = requestRedraw;
		_invalidateIsland = invalidateIsland;
		_queueSettingsEdit = queueSettingsEdit;
		_updateIdleMediaState = updateIdleMediaState;
		_clearTaskbarArtwork = clearTaskbarArtwork;
		_hasOpenMediaPanel = hasOpenMediaPanel;
		_focusActive = focusActive;
		_audioVolume = audioVolume;
		_queueMuteToggle = queueMuteToggle;
		_scheduleSettledRedraw = scheduleSettledRedraw;
		_hasHoveredNotice = hasHoveredNotice;
		_setDeleteHotkeyEnabled = setDeleteHotkeyEnabled;
	}

	internal MediaSession Session => _mediaSession;

	internal LyricsService Lyrics => _lyricsService;

	internal SKImage? Artwork => _mediaArtwork;

	internal int ArtworkVersion => _mediaArtworkVersion;

	internal void Wire()
	{
		_mediaSession.SnapshotChanged += _invalidateIsland;
		_lyricsService.LyricsChanged += _invalidateIsland;
		_ = _mediaSession.InitializeAsync();
		_musicSessionMonitor.SaveTestSourceIconIfRequested();
	}

	internal void NoteMusicVolumeActivity()
	{
		_musicVolumeVisibleUntil = _elapsedSeconds() + 0.9;
	}

	// Only bridge gaps between real media sessions. A clean launch starts on the idle face.
	private struct MediaPresence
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

	internal void TickSession()
	{
		MediaSnapshot snapshot = _mediaSession.Snapshot;
		double nowSeconds = _elapsedSeconds();
		bool available = _mediaPresence.Update(snapshot.HasSession, nowSeconds);
		IReadOnlyList<IslandWindow> windows = _windows();
		foreach (IslandWindow window in windows)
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
		_updateIdleMediaState(snapshot, nowSeconds);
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
				foreach (IslandWindow window in windows)
				{
					if (window.PanelController.Mode == IslandMode.Compact
						&& window.PanelController.PrimaryActivity == IslandActivity.Media)
					{
						window.PanelController.Pulse();
					}
				}
			}
			_lastMediaTitle = trackKey;
			_requestRedraw();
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
			_clearTaskbarArtwork();
			_mediaArtwork?.Dispose();
			_mediaArtwork = artwork;
			_lyricsDrawer?.SetArtwork(CloneImage(artwork));
			_requestRedraw();
		}
	}

	internal void TickAudio(double nowSeconds)
	{
		bool mediaPanelVisible = _hasOpenMediaPanel();
		bool compactVisualizerVisible = false;
		IReadOnlyList<IslandWindow> windows = _windows();
		foreach (IslandWindow window in windows)
		{
			compactVisualizerVisible |= !window.IsHidden && !window.PanelController.ReduceMotion
				&& window.PanelController.Mode == IslandMode.Compact
				&& window.PanelController.PrimaryActivity == IslandActivity.Media;
		}
		MediaSnapshot media = _mediaSession.Snapshot;
		bool spectrumActive = compactVisualizerVisible && !_focusActive() && media.HasSession && media.IsPlaying;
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
		VolumeSnapshot audioVolume = _audioVolume();
		if (mediaPanelVisible && audioVolume != _lastAudioOutputVolume)
		{
			_musicVolumeVisibleUntil = Math.Max(_musicVolumeVisibleUntil, nowSeconds + 0.9);
		}
		_lastAudioOutputVolume = audioVolume;
		float musicPeak = compactVisualizerVisible ? _musicSessionMonitor.Peak : 0f;
		MusicVolume musicVolume = new MusicVolume(true, audioVolume.Level, audioVolume.Muted, _musicVolumeVisibleUntil);
		foreach (IslandWindow window in windows)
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
		_setDeleteHotkeyEnabled(_hasHoveredNotice());
	}

	private static SKImage? CloneImage(SKImage? image)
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

	public void Dispose()
	{
		_lyricsService.Dispose();
		_lyricsDrawer?.Dispose();
		_mediaSession.Dispose();
		_musicSessionMonitor.Dispose();
		_audioSpectrumMonitor.Dispose();
		_mediaArtwork?.Dispose();
	}
}
