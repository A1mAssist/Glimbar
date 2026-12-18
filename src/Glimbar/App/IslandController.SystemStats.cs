using System;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void UpdateSystemStats()
	{
		ForegroundWindowWatcher? foregroundWatcher = null;
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
			{
				foregroundWatcher = islandWindow.ForegroundWatcher;
				break;
			}
		}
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
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
				return true;
		}
		return false;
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
		return IsIdleOrStatsVisible() || _desktopWidgets.IsVisible(WidgetTiles.Stats);
	}

	private bool NeedsGpuStats()
	{
		if (_desktopWidgets.IsVisible(WidgetTiles.Stats))
			return true;
		if ((_settings.OverlayItems & OverlayItem.Gpu) != 0 && IsOverlayStripVisible())
			return true;
		bool statsWidgetEnabled = false;
		foreach (WidgetTiles widget in _widgets.GetEnabledWidgetTiles(_settings))
		{
			if (widget == WidgetTiles.Stats)
			{
				statsWidgetEnabled = true;
				break;
			}
		}
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (islandWindow.IsHidden)
				continue;
			var panel = islandWindow.PanelController;
			if (panel.Mode == IslandMode.Expanded && panel.CurrentPanel == CardPanel.Widgets && statsWidgetEnabled)
				return true;
		}
		return false;
	}

	private bool IsIdleOrStatsVisible()
	{
		if (global::Glimbar.Core.Widgets.Data.IdleFaceCatalog.IsComputerFace(_idleFace.Kind))
		{
			foreach (IslandWindow islandWindow in _islandWindows)
			{
				if (_idleFace.ShouldShow(islandWindow))
					return true;
			}
		}
		bool statsWidgetEnabled = false;
		foreach (WidgetTiles widget in _widgets.GetEnabledWidgetTiles(_settings))
		{
			if (widget == WidgetTiles.Stats)
			{
				statsWidgetEnabled = true;
				break;
			}
		}
		bool resourceMetrics = OverlayStripMetrics.HasResourceMetrics(_settings.OverlayItems);
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (islandWindow.IsHidden)
				continue;
			var panel = islandWindow.PanelController;
			if ((panel.OverlayActive && resourceMetrics)
				|| (panel.Mode == IslandMode.Expanded && panel.CurrentPanel == CardPanel.Widgets && statsWidgetEnabled))
				return true;
		}
		return false;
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
