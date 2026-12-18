using System;
using System.Media;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Focus;

internal sealed class FocusTimerCoordinator
{
	private readonly Func<double> _elapsedSeconds;
	private readonly Action<Action<CardPanelController>> _forEachPanel;
	private readonly Action<WidgetTiles> _invalidateWidgetCache;
	private readonly Action _invalidateIsland;
	private readonly Action<HudKind, float, string> _showHud;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly float _batteryHudSeconds;
	private readonly FocusTimer _timer = new();

	internal FocusTimerCoordinator(
		Func<double> elapsedSeconds,
		Action<Action<CardPanelController>> forEachPanel,
		Action<WidgetTiles> invalidateWidgetCache,
		Action invalidateIsland,
		Action<HudKind, float, string> showHud,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		float batteryHudSeconds)
	{
		_elapsedSeconds = elapsedSeconds;
		_forEachPanel = forEachPanel;
		_invalidateWidgetCache = invalidateWidgetCache;
		_invalidateIsland = invalidateIsland;
		_showHud = showHud;
		_queueSettingsEdit = queueSettingsEdit;
		_batteryHudSeconds = batteryHudSeconds;
	}

	internal FocusTimer Timer => _timer;

	internal bool IsPaused => _timer.IsPaused;

	internal bool IsActive() => _timer.IsActive();

	internal bool IsRunning() => _timer.IsRunning();

	internal string? GetBarTimerText(double nowSeconds) =>
		_timer.IsActive() ? _timer.GetRemainingText(nowSeconds) : null;

	internal void Toggle()
	{
		_timer.Toggle(_elapsedSeconds());
		_forEachPanel(panel => panel.SetFocusTimerActive(_timer.IsActive()));
		_invalidateWidgetCache(WidgetTiles.Timer);
		_invalidateIsland();
	}

	internal void Tick(double nowSeconds)
	{
		TimerPhase? timerPhase = _timer.Advance(nowSeconds);
		if (!timerPhase.HasValue)
			return;

		TimerPhase completed = timerPhase.GetValueOrDefault();
		_showHud(HudKind.TimerDone, _batteryHudSeconds,
			(completed == TimerPhase.Focus) ? GlimbarLocalization.Translate("Focus done, take a break") : GlimbarLocalization.Translate("Break over"));
		_forEachPanel(panel => panel.SetFocusTimerActive(_timer.IsActive()));
		_invalidateWidgetCache(WidgetTiles.Timer);
		try
		{
			SystemSounds.Asterisk.Play();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Focus timer sound unavailable: " + exception.Message);
		}
	}

	internal void Reset()
	{
		_timer.Reset();
		_forEachPanel(panel => panel.SetFocusTimerActive(false));
		_invalidateWidgetCache(WidgetTiles.Timer);
	}

	internal void AdjustDuration(bool roundUp)
	{
		if (_timer.IsActive())
			return;

		int minutes = FocusTimer.RoundMinutes(_timer.FocusSeconds / 60, roundUp);
		_timer.FocusSeconds = minutes * 60;
		_invalidateWidgetCache(WidgetTiles.Timer);
		_queueSettingsEdit(settings => settings with { FocusMinutes = minutes });
	}

	internal void ApplySettings(AppSettings settings)
	{
		_timer.FocusSeconds = Math.Max(60, settings.FocusMinutes * 60);
		_timer.BreakSeconds = Math.Max(60, settings.BreakMinutes * 60);
	}
}
