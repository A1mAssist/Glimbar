using System.Media;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Rendering;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void ToggleFocusTimer()
	{
		_focusTimer.Toggle(_uptimeStopwatch.Elapsed.TotalSeconds);
		ForEachCardPanel((CardPanelController panel) =>
		{
			panel.SetFocusTimerActive(_focusTimer.IsActive());
		});
		_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
		InvalidateIsland();
	}

	private void TickFocusTimer(double nowSeconds)
	{
		TimerPhase? timerPhase = _focusTimer.Advance(nowSeconds);
		if (timerPhase.HasValue)
		{
			TimerPhase valueOrDefault = timerPhase.GetValueOrDefault();
			ShowHud(HudKind.TimerDone, _islandMetrics.BatteryHudSeconds, (valueOrDefault == TimerPhase.Focus) ? GlimbarLocalization.Translate("Focus done, take a break") : GlimbarLocalization.Translate("Break over"));
			ForEachCardPanel((CardPanelController cardPanel) =>
			{
				cardPanel.SetFocusTimerActive(_focusTimer.IsActive());
			});
			_widgets.InvalidateWidgetTileCache(WidgetTiles.Timer);
			try
			{
				SystemSounds.Asterisk.Play();
			}
			catch (System.Exception ex)
			{
				AppLogger.Log("Focus timer sound unavailable: " + ex.Message);
			}
		}
	}
}
