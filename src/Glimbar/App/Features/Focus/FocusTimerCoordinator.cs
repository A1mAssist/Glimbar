using System;
using System.Diagnostics;
using System.Media;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Focus;

internal sealed class FocusTimerCoordinator
{
	private readonly Stopwatch _uptimeStopwatch;
	private readonly HudCoordinator _hud;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly float _batteryHudSeconds;
	private readonly FocusTimer _timer = new();
	private DisplayCoordinator _display = null!;
	private WidgetCoordinator _widgets = null!;

	internal FocusTimerCoordinator(
		Stopwatch uptimeStopwatch,
		HudCoordinator hud,
		SettingsCoordinator settingsCoordinator,
		float batteryHudSeconds)
	{
		_uptimeStopwatch = uptimeStopwatch;
		_hud = hud;
		_settingsCoordinator = settingsCoordinator;
		_batteryHudSeconds = batteryHudSeconds;
	}

	internal void AttachCollaborators(DisplayCoordinator display, WidgetCoordinator widgets)
	{
		_display = display;
		_widgets = widgets;
	}

	internal FocusTimer Timer => _timer;

	internal bool IsPaused => _timer.IsPaused;

	internal bool IsActive() => _timer.IsActive();

	internal bool IsRunning() => _timer.IsRunning();

	internal string? GetBarTimerText(double nowSeconds) =>
		_timer.IsActive() ? _timer.GetRemainingText(nowSeconds) : null;

	internal void Toggle()
	{
		_timer.Toggle(_uptimeStopwatch.Elapsed.TotalSeconds);
		_display.ForEachCardPanel(panel => panel.SetFocusTimerActive(_timer.IsActive()));
		_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
		_display.InvalidateIsland();
	}

	internal void Tick(double nowSeconds)
	{
		TimerPhase? timerPhase = _timer.Advance(nowSeconds);
		if (!timerPhase.HasValue)
			return;

		TimerPhase completed = timerPhase.GetValueOrDefault();
		_hud.Show(HudKind.TimerDone, _batteryHudSeconds,
			(completed == TimerPhase.Focus) ? GlimbarLocalization.Translate("Focus done, take a break") : GlimbarLocalization.Translate("Break over"));
		_display.ForEachCardPanel(panel => panel.SetFocusTimerActive(_timer.IsActive()));
		_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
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
		_display.ForEachCardPanel(panel => panel.SetFocusTimerActive(false));
		_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
	}

	internal void AdjustDuration(bool roundUp)
	{
		if (_timer.IsActive())
			return;

		int minutes = FocusTimer.RoundMinutes(_timer.FocusSeconds / 60, roundUp);
		_timer.FocusSeconds = minutes * 60;
		_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
		_settingsCoordinator.QueueSettingsEdit(settings => settings with { FocusMinutes = minutes });
	}

	internal void ApplySettings(AppSettings settings)
	{
		_timer.FocusSeconds = Math.Max(60, settings.FocusMinutes * 60);
		_timer.BreakSeconds = Math.Max(60, settings.BreakMinutes * 60);
	}
}
