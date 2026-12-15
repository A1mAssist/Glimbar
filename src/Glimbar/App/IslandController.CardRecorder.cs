using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private string ResolveEffectiveSurface(AppSettings settings)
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

	private void SubscribeRecorderCallback()
	{
		_cardRecorder.CaptureShortcutPressed += HandleRecorderStateChanged;
	}

	private void HandleRecorderStateChanged()
	{
		if (ShouldEnableCaptureExclusion(_settings))
		{
			if (Interlocked.Exchange(ref _captureExclusionActive, 1) == 0)
			{
				ScreenCaptureService.SetPausedForCardRecorder(true);
			}
			if (CaptureExclusionState.SetCardRecorderActive(true))
			{
				UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
			}
			InvalidateIsland();
		}
	}

	private void TickCardRecorder(double nowSeconds)
	{
		_cardRecorder.PollIfDue(nowSeconds);
		bool captureExclusionEnabled = ShouldEnableCaptureExclusion(_settings);
		OfferInstantReplay(captureExclusionEnabled);
		_cardRecorder.SetShortcutMonitoringEnabled(captureExclusionEnabled && !CaptureGlassSnapshot);
		if (captureExclusionEnabled && _cardRecorder.HasRecordingIndicators())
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
		ApplyThemeToSurfaces(_settings);
		AppLogger.Log(recorderActive ? ("Card recorder: it records; Glass shows Pure black until it stops (" + _cardRecorder.DescribeRecordingIndicators() + ")") : "Card recorder: it stopped; Glass is back");
		InvalidateIsland();
	}

	private void OfferInstantReplay(bool recordingActive)
	{
		if (!recordingActive || _offeredInstantReplay || _settings.HasSeenReplayGlassBox || !_cardRecorder.IsInstantReplayEnabled() || _islandWindows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame))
		{
			return;
		}
		_offeredInstantReplay = true;
		_pendingSettingsUpdates.Enqueue((AppSettings current) =>
		{
			AppSettings settings = current with { };
			settings.HasSeenReplayGlassBox = true;
			return settings;
		});
		AppLogger.Log("Card recorder: Instant Replay is on with Glass; the box offers another look");
		IslandWindowHost.ShowBorderlessCapturePrompt(_settings, () =>
		{
			PostToMainThread(() =>
			{
				OpenSettingsSection("Appearance", "Appearance");
			});
		}, () =>
		{
			PostToMainThread(() =>
			{
				_pendingSettingsUpdates.Enqueue((AppSettings current) =>
				{
					AppSettings settings = current with { };
					settings.GlassInRecordings = true;
					return settings;
				});
			});
		});
	}

	private void ResetInstantReplayPromptOnThemeChange(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || !ThemePalette.UsesGlassBlur(settings.Surface) || ThemePalette.UsesGlassBlur(previous.Surface))
		{
			return;
		}
		_offeredInstantReplay = false;
		if (settings.HasSeenReplayGlassBox)
		{
			_pendingSettingsUpdates.Enqueue((AppSettings current) =>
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
		ResetTaskbarOverlays();
		UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
	}

	private void ApplyThemeToSurfaces(AppSettings settings)
	{
		ThemePalette palette = ThemePalette.Resolve(ResolveEffectiveSurface(settings), settings.Accent, settings.AccentCustom);
		foreach (TaskbarOverlayController item in GetTaskbarOverlays())
		{
			item.TaskbarRenderer.Theme = palette;
			item.NeedsRedraw = true;
		}
		LiquidMorphController.FillColor = palette.Pill.WithAlpha((byte)(palette.Glass ? 217 : byte.MaxValue));
		_browserChromeController.SetTheme(palette, ComputeRevealWidth(settings, 1f));
		_phoneDrawer?.ApplyTheme(palette, ComputeRevealWidth(settings, 0.6f));
		foreach (IslandWindow window in _islandWindows)
		{
			window.Renderer.Theme = palette;
			window.SetAcrylicEnabled(palette.Acrylic);
			window.NeedsRedraw = true;
		}
		InvalidateDesktopWidgetRenderCache();
		_redraw.Request();
	}

	private void DisposeCardRecorder()
	{
		_cardRecorder.Dispose();
	}
}
