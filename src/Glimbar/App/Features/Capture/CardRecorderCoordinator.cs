using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Capture;

internal sealed class CardRecorderCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly IReadOnlyList<IslandWindow> _windows;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly Action _invalidateIsland;
	private readonly Action<Action> _postToMainThread;
	private readonly Action<AppSettings, Action, Action> _showBorderlessCapturePrompt;
	// Built later in composition; recorder monitoring starts from the frame loop.
	private SettingsPreferencesCoordinator _settingsPreferences = null!;

	private readonly CardRecorderService _recorder = new();
	private bool _cardRecorderActive;
	private double _recorderActiveUntil;
	private int _captureExclusionActive;
	private double _captureExclusionReleaseAt;
	private bool _offeredInstantReplay;

	internal CardRecorderCoordinator(
		RuntimeSettingsStore settingsStore,
		SettingsCoordinator settingsCoordinator,
		IReadOnlyList<IslandWindow> windows,
		TaskbarOverlayCoordinator taskbarOverlays,
		Action invalidateIsland,
		Action<Action> postToMainThread,
		Action<AppSettings, Action, Action> showBorderlessCapturePrompt)
	{
		_settingsStore = settingsStore;
		_settingsCoordinator = settingsCoordinator;
		_windows = windows;
		_taskbarOverlays = taskbarOverlays;
		_invalidateIsland = invalidateIsland;
		_postToMainThread = postToMainThread;
		_showBorderlessCapturePrompt = showBorderlessCapturePrompt;
	}

	internal void AttachCollaborators(SettingsPreferencesCoordinator settingsPreferences) =>
		_settingsPreferences = settingsPreferences;

	internal bool Active => _cardRecorderActive;

	internal string ResolveEffectiveSurface(AppSettings settings)
	{
		return CaptureRecorderState.ResolveCaptureSurface(settings.Surface, ThemePalette.UsesGlassBlur(settings.Surface), _cardRecorderActive);
	}

	private bool ShouldEnableCaptureExclusion(AppSettings settings)
	{
		if ((ThemePalette.UsesGlassBlur(settings.Surface) || settings.Surface == "acrylic") && !settings.HideFromCaptures)
		{
			return !WindowCaptureService.IsWindowCaptureEnabled();
		}
		return false;
	}

	internal void Subscribe()
	{
		_recorder.CaptureShortcutPressed += HandleRecorderStateChanged;
	}

	private void HandleRecorderStateChanged()
	{
		if (ShouldEnableCaptureExclusion(_settingsStore.Current))
		{
			if (Interlocked.Exchange(ref _captureExclusionActive, 1) == 0)
			{
				ScreenCaptureService.SetPausedForCardRecorder(true);
			}
			if (CaptureExclusionState.SetCardRecorderActive(true))
			{
				UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
			}
			_invalidateIsland();
		}
	}

	internal void Tick(double nowSeconds)
	{
		_recorder.PollIfDue(nowSeconds);
		bool captureExclusionEnabled = ShouldEnableCaptureExclusion(_settingsStore.Current);
		OfferInstantReplay(captureExclusionEnabled);
		_recorder.SetShortcutMonitoringEnabled(captureExclusionEnabled && !CaptureCoordinator.CaptureGlassSnapshot);
		if (captureExclusionEnabled && _recorder.HasRecordingIndicators())
		{
			_recorderActiveUntil = nowSeconds + 5.0;
		}
		bool recorderActive = captureExclusionEnabled && nowSeconds < _recorderActiveUntil;
		UpdateCaptureExclusionCooldown(nowSeconds, recorderActive);
		if (recorderActive == _cardRecorderActive)
		{
			if (!recorderActive && CaptureExclusionState.SetCardRecorderActive(false))
			{
				ReapplyCaptureExclusion();
				_captureExclusionReleaseAt = nowSeconds + 0.3;
			}
			return;
		}
		_cardRecorderActive = recorderActive;
		if (recorderActive)
		{
			if (Interlocked.Exchange(ref _captureExclusionActive, 1) == 0)
			{
				ScreenCaptureService.SetPausedForCardRecorder(true);
			}
			if (CaptureExclusionState.SetCardRecorderActive(true))
			{
				ReapplyCaptureExclusion();
			}
		}
		else
		{
			if (Interlocked.Exchange(ref _captureExclusionActive, 1) == 0)
			{
				ScreenCaptureService.SetPausedForCardRecorder(true);
			}
			_captureExclusionReleaseAt = nowSeconds + 0.3;
			if (CaptureExclusionState.SetCardRecorderActive(false))
			{
				ReapplyCaptureExclusion();
			}
		}
		_settingsPreferences.ApplyThemeToSurfaces(_settingsStore.Current);
		AppLogger.Log(recorderActive ? ("Card recorder: it records; Glass shows Pure black until it stops (" + _recorder.DescribeRecordingIndicators() + ")") : "Card recorder: it stopped; Glass is back");
		_invalidateIsland();
	}

	private void OfferInstantReplay(bool recordingActive)
	{
		if (!recordingActive || _offeredInstantReplay || _settingsStore.Current.HasSeenReplayGlassBox || !_recorder.IsInstantReplayEnabled() || _windows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame))
		{
			return;
		}
		_offeredInstantReplay = true;
		_settingsStore.QueueEdit((AppSettings current) =>
		{
			AppSettings settings = current with { };
			settings.HasSeenReplayGlassBox = true;
			return settings;
		});
		AppLogger.Log("Card recorder: Instant Replay is on with Glass; the box offers another look");
		_showBorderlessCapturePrompt(_settingsStore.Current, () =>
		{
			_postToMainThread(() =>
			{
				_settingsCoordinator.OpenSettingsSection("Appearance", "Appearance");
			});
		}, () =>
		{
			_postToMainThread(() =>
			{
				_settingsStore.QueueEdit((AppSettings current) =>
				{
					AppSettings settings = current with { };
					settings.GlassInRecordings = true;
					return settings;
				});
			});
		});
	}

	internal void ResetInstantReplayPromptOnThemeChange(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || !ThemePalette.UsesGlassBlur(settings.Surface) || ThemePalette.UsesGlassBlur(previous.Surface))
		{
			return;
		}
		_offeredInstantReplay = false;
		if (settings.HasSeenReplayGlassBox)
		{
			_settingsStore.QueueEdit((AppSettings current) =>
			{
				AppSettings appSettings = current with { };
				appSettings.HasSeenReplayGlassBox = false;
				return appSettings;
			});
		}
	}

	private void UpdateCaptureExclusionCooldown(double nowSeconds, bool captureActive)
	{
		if (!captureActive && !(nowSeconds < _captureExclusionReleaseAt) && Volatile.Read(in _captureExclusionActive) != 0 && Interlocked.Exchange(ref _captureExclusionActive, 0) == 1)
		{
			ScreenCaptureService.SetPausedForCardRecorder(false);
		}
	}

	private void ReapplyCaptureExclusion()
	{
		_taskbarOverlays.ResetTaskbarOverlays();
		UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
	}

	public void Dispose()
	{
		_recorder.Dispose();
	}
}
