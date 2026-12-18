using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Capture;

internal sealed class CardRecorderCoordinator : IDisposable
{
	private readonly Func<AppSettings> _settings;
	private readonly Func<IReadOnlyList<IslandWindow>> _windows;
	private readonly Action _invalidateIsland;
	private readonly Action<AppSettings> _applyThemeToSurfaces;
	private readonly Action _resetTaskbarOverlays;
	private readonly Action<Action> _postToMainThread;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action<string, string> _openSettingsSection;
	private readonly Action<AppSettings, Action, Action> _showBorderlessCapturePrompt;

	private readonly CardRecorderService _recorder = new();
	private bool _cardRecorderActive;
	private double _recorderActiveUntil;
	private int _captureExclusionActive;
	private double _captureExclusionReleaseAt;
	private bool _offeredInstantReplay;

	internal CardRecorderCoordinator(
		Func<AppSettings> settings,
		Func<IReadOnlyList<IslandWindow>> windows,
		Action invalidateIsland,
		Action<AppSettings> applyThemeToSurfaces,
		Action resetTaskbarOverlays,
		Action<Action> postToMainThread,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action<string, string> openSettingsSection,
		Action<AppSettings, Action, Action> showBorderlessCapturePrompt)
	{
		_settings = settings;
		_windows = windows;
		_invalidateIsland = invalidateIsland;
		_applyThemeToSurfaces = applyThemeToSurfaces;
		_resetTaskbarOverlays = resetTaskbarOverlays;
		_postToMainThread = postToMainThread;
		_queueSettingsEdit = queueSettingsEdit;
		_openSettingsSection = openSettingsSection;
		_showBorderlessCapturePrompt = showBorderlessCapturePrompt;
	}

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
		if (ShouldEnableCaptureExclusion(_settings()))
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
		bool captureExclusionEnabled = ShouldEnableCaptureExclusion(_settings());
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
		_applyThemeToSurfaces(_settings());
		AppLogger.Log(recorderActive ? ("Card recorder: it records; Glass shows Pure black until it stops (" + _recorder.DescribeRecordingIndicators() + ")") : "Card recorder: it stopped; Glass is back");
		_invalidateIsland();
	}

	private void OfferInstantReplay(bool recordingActive)
	{
		if (!recordingActive || _offeredInstantReplay || _settings().HasSeenReplayGlassBox || !_recorder.IsInstantReplayEnabled() || _windows().Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame))
		{
			return;
		}
		_offeredInstantReplay = true;
		_queueSettingsEdit((AppSettings current) =>
		{
			AppSettings settings = current with { };
			settings.HasSeenReplayGlassBox = true;
			return settings;
		});
		AppLogger.Log("Card recorder: Instant Replay is on with Glass; the box offers another look");
		_showBorderlessCapturePrompt(_settings(), () =>
		{
			_postToMainThread(() =>
			{
				_openSettingsSection("Appearance", "Appearance");
			});
		}, () =>
		{
			_postToMainThread(() =>
			{
				_queueSettingsEdit((AppSettings current) =>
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
			_queueSettingsEdit((AppSettings current) =>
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
		_resetTaskbarOverlays();
		UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
	}

	public void Dispose()
	{
		_recorder.Dispose();
	}
}
