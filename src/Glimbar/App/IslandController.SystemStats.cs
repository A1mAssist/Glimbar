using System;
using System.Linq;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void UpdateSystemStats()
	{
		ForegroundWindowWatcher? foregroundWatcher = _islandWindows.FirstOrDefault((IslandWindow islandWindow) => !islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)?.ForegroundWatcher;
		_systemStatsReader.SetFocusProcessIds(foregroundWatcher?.TopWindowProcessId ?? 0, foregroundWatcher?.GetFullscreenProcessId() ?? 0, (foregroundWatcher != null && foregroundWatcher.ForegroundIsGame) ? foregroundWatcher.ForegroundPid : 0);
		if (foregroundWatcher == null || !OverlayStripMetrics.HasFrameMetrics(_settings.OverlayItems))
		{
			_fpsCounterPermission.Stop();
			return;
		}
		_fpsCounterPermission.UpdateTrackedProcesses(foregroundWatcher.TopWindowProcessId, foregroundWatcher.GetFullscreenProcessId(), foregroundWatcher.ForegroundIsGame ? foregroundWatcher.ForegroundPid : 0);
		_fpsCounterPermission.SetFrameTimeGraphEnabled(_settings.OverlayFrametime);
		_fpsCounterPermission.EnsureTraceSession();
		_fpsCounterPermission.Tick();
	}

	private bool IsOverlayStripVisible()
	{
		return _islandWindows.Any((IslandWindow islandWindow) => !islandWindow.IsHidden && islandWindow.PanelController.OverlayActive);
	}

	private bool IsStatsStripVisible()
	{
		if (IsOverlayStripVisible())
		{
			if (!OverlayStripMetrics.HasFrameMetrics(_settings.OverlayItems))
			{
				return OverlayStripMetrics.HasResourceMetrics(_settings.OverlayItems);
			}
			return true;
		}
		return false;
	}

	private bool NeedsSystemStats()
	{
		if (!IsIdleOrStatsVisible() && !IsDesktopWidgetVisible(WidgetTiles.Stats))
		{
			return _deckServer?.HasRecentActivity() == true;
		}
		return true;
	}

	private bool IsIdleOrStatsVisible()
	{
		if (!global::Glimbar.Core.Widgets.Data.IdleFaceCatalog.IsComputerFace(IdleFaceKind) || !_islandWindows.Any(ShouldShowIdleFace))
		{
			return _islandWindows.Any((IslandWindow islandWindow) => !islandWindow.IsHidden && ((islandWindow.PanelController.OverlayActive && OverlayStripMetrics.HasResourceMetrics(_settings.OverlayItems)) || (islandWindow.PanelController.Mode == IslandMode.Expanded && islandWindow.PanelController.CurrentPanel == CardPanel.Widgets && GetEnabledWidgetTiles(_settings).Contains(WidgetTiles.Stats))));
		}
		return true;
	}

	private bool IsMediaVisibleWithMotionSetting(bool side)
	{
		if (!_mediaSession.Snapshot.IsPlaying)
		{
			return false;
		}
		foreach (IslandWindow item in _islandWindows)
		{
			if (item.PanelController.ReduceMotion == side && (item.PanelController.Mode == IslandMode.Compact || (item.PanelController.Mode == IslandMode.Expanded && item.PanelController.CurrentPanel == CardPanel.Media)))
			{
				return true;
			}
		}
		return false;
	}
}
