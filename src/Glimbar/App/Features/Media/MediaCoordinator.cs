using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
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

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly LiquidMorphService _liquidMorph;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly TaskbarSceneCoordinator _taskbarScenes;
	private readonly IslandPanelState _panelState;
	private readonly FocusTimerCoordinator _focusCoordinator;
	private readonly AudioCoordinator _audio;
	private readonly NotificationCoordinator _notifications;
	private readonly GlobalHotkeyService _globalHotkeys;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private IdleFaceCoordinator _idleFace = null!;
	private PanelCoordinator _panelCoordinator = null!;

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
	private bool _wasMediaPanelVisible;
	private IReadOnlyList<int>? _lastSpectrumProcessIds;

	internal MediaCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		IReadOnlyList<IslandWindow> islandWindows,
		LiquidMorphService liquidMorph,
		SettingsCoordinator settingsCoordinator,
		TaskbarSceneCoordinator taskbarScenes,
		IslandPanelState panelState,
		FocusTimerCoordinator focus,
		AudioCoordinator audio,
		NotificationCoordinator notifications,
		GlobalHotkeyService globalHotkeys)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_islandWindows = islandWindows;
		_liquidMorph = liquidMorph;
		_settingsCoordinator = settingsCoordinator;
		_taskbarScenes = taskbarScenes;
		_panelState = panelState;
		_focusCoordinator = focus;
		_audio = audio;
		_notifications = notifications;
		_globalHotkeys = globalHotkeys;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw, IdleFaceCoordinator idleFace, PanelCoordinator panelCoordinator)
	{
		_display = display;
		_redraw = redraw;
		_idleFace = idleFace;
		_panelCoordinator = panelCoordinator;
	}

	private void InvalidateIsland() => _display.InvalidateIsland();

	internal MediaSession Session => _mediaSession;

	internal LyricsService Lyrics => _lyricsService;

	internal SKImage? Artwork => _mediaArtwork;

	internal int ArtworkVersion => _mediaArtworkVersion;

	internal void Wire()
	{
		_mediaSession.SnapshotChanged += InvalidateIsland;
		_lyricsService.LyricsChanged += InvalidateIsland;
		_ = _mediaSession.InitializeAsync();
		_musicSessionMonitor.SaveTestSourceIconIfRequested();
	}

	internal void NoteMusicVolumeActivity()
	{
		_musicVolumeVisibleUntil = _uptimeStopwatch.Elapsed.TotalSeconds + 0.9;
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
		double nowSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		bool available = _mediaPresence.Update(snapshot.HasSession, nowSeconds);
		IReadOnlyList<IslandWindow> windows = _islandWindows;
		for (int i = 0; i < windows.Count; i++)
		{
			var window = windows[i];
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
		_idleFace.UpdateMediaState(snapshot, nowSeconds);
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
			float compactWidth = 0f;
			bool hasCompactWidth = false;
			foreach (IslandWindow window in windows)
			{
				if (!hasCompactWidth)
				{
					compactWidth = window.Renderer.MeasureCompactMediaWidth(snapshot, window.PanelController.CompactArtworkInset);
					hasCompactWidth = true;
				}
				if (window.PanelController.SetCompactMediaTitleWidth(compactWidth))
				{
					window.NeedsRedraw = true;
				}
				if (_lastMediaTitle.Length > 0 && snapshot.HasSession
					&& window.PanelController.Mode == IslandMode.Compact
					&& window.PanelController.PrimaryActivity == IslandActivity.Media)
				{
					window.PanelController.Pulse();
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
			_taskbarScenes.ClearArtwork();
			_mediaArtwork?.Dispose();
			_mediaArtwork = artwork;
			_lyricsDrawer?.SetArtwork(CloneImage(artwork));
			_redraw.Request();
		}
	}

	internal void TickAudio(double nowSeconds)
	{
		bool mediaPanelVisible = _panelState.HasOpenMediaPanel();
		if (mediaPanelVisible && !_wasMediaPanelVisible) _mediaSession.RequestSessionRecoveryCheck();
		_wasMediaPanelVisible = mediaPanelVisible;
		MediaSnapshot media = _mediaSession.Snapshot;
		bool mediaPlaying = media.HasSession && media.IsPlaying;
		_audioSpectrumMonitor.Update(mediaPlaying);
		bool compactVisualizerVisible = false;
		IReadOnlyList<IslandWindow> windows = _islandWindows;
		for (int i = 0; i < windows.Count; i++)
		{
			var window = windows[i];
			if (!window.IsHidden && !window.PanelController.ReduceMotion
				&& window.PanelController.Mode == IslandMode.Compact
				&& window.PanelController.PrimaryActivity == IslandActivity.Media)
			{
				compactVisualizerVisible = true;
				break;
			}
		}
		// Keep renderer bands warm while the card is open so the first compact frame
		// already has real levels instead of waiting one tick for a fresh FFT packet.
		bool spectrumActive = !_focusCoordinator.IsActive() && mediaPlaying;
		Span<float> spectrum = stackalloc float[AudioSpectrumMonitor.BandCount];
		bool hasSpectrum = spectrumActive && _audioSpectrumMonitor.TryCopyBands(spectrum);
		bool needsMeter = compactVisualizerVisible && !hasSpectrum;
		try
		{
			// A paused player can restart. Keep the session scan, not the peak reads.
			_musicSessionMonitor.UpdateSource(media.HasSession ? media.AppId : "",
				mediaPanelVisible || needsMeter, nowSeconds, wantPeak: needsMeter && mediaPlaying);
			IReadOnlyList<int> targetProcessIds = _musicSessionMonitor.ActiveProcessIds;
			if (!ReferenceEquals(targetProcessIds, _lastSpectrumProcessIds))
			{
				_lastSpectrumProcessIds = targetProcessIds;
				_audioSpectrumMonitor.SetTargetProcessIds(targetProcessIds);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Music app: " + exception.Message);
		}
		VolumeSnapshot audioVolume = _audio.VolumeSnapshot;
		if (mediaPanelVisible && audioVolume != _lastAudioOutputVolume)
		{
			_musicVolumeVisibleUntil = Math.Max(_musicVolumeVisibleUntil, nowSeconds + 0.9);
		}
		_lastAudioOutputVolume = audioVolume;
		float musicPeak = compactVisualizerVisible ? _musicSessionMonitor.Peak : 0f;
		MusicVolume musicVolume = new MusicVolume(true, audioVolume.Level, audioVolume.Muted, _musicVolumeVisibleUntil);
		for (int i = 0; i < windows.Count; i++)
		{
			var window = windows[i];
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
		_globalHotkeys.SetDeleteHotkeyEnabled(_notifications.GetHoveredNotice() is not null);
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
