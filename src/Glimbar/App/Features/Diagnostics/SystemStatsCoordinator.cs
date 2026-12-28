using System;
using System.Collections.Generic;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class SystemStatsCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly WidgetCoordinator _widgets;
	private readonly MediaCoordinator _media;
	private readonly SystemStatsReader _systemStatsReader = new SystemStatsReader();
	private readonly DisplayPowerMonitor _displayPower = new DisplayPowerMonitor();
	private readonly FpsCounterPermission _fpsCounterPermission = new FpsCounterPermission();
	private readonly IdleFaceCoordinator _idleFace;
	private long _nextSessionCheckAt;
	private bool _sessionLocked;

	internal SystemStatsCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		DesktopWidgetCoordinator desktopWidgets,
		WidgetCoordinator widgets,
		MediaCoordinator media,
		IdleFaceCoordinator idleFace)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_desktopWidgets = desktopWidgets;
		_widgets = widgets;
		_media = media;
		_idleFace = idleFace;
	}

	internal StatsSnapshot Current => _systemStatsReader.Current;
	internal CpuTemperatureMonitor CpuTemperature => _systemStatsReader.CpuTemperature;

	internal FrameTimeGraph? FrameTimes => _fpsCounterPermission.FrameTimes;

	internal float? GetSmoothedFps() => _fpsCounterPermission.GetSmoothedFps();

	internal static StatsDemand OverlayDemand(OverlayItem items)
	{
		var demand = StatsDemand.None;
		if ((items & OverlayItem.Cpu) != 0) demand |= StatsDemand.Cpu | StatsDemand.CpuTemperature;
		if ((items & OverlayItem.Gpu) != 0) demand |= StatsDemand.Gpu;
		if ((items & OverlayItem.Ram) != 0) demand |= StatsDemand.Memory;
		if ((items & (OverlayItem.Network | OverlayItem.Upload)) != 0) demand |= StatsDemand.Network;
		return demand;
	}

	internal void UpdateSystemStats(bool statsVisible, bool remindersExpanded)
	{
		if (IsSamplingPaused())
		{
			_systemStatsReader.RequestSampleIfDue(0, StatsDemand.None);
			_fpsCounterPermission.Stop();
			return;
		}

		var demand = _desktopWidgets.IsVisible(WidgetTiles.Stats) ? StatsDemand.Overview : StatsDemand.None;
		bool widget = !remindersExpanded && _widgets.IsWidgetPanelVisibleFor(WidgetTiles.Stats);
		bool computer = IdleFaceCatalog.IsComputerFace(_idleFace.Kind);
		var overlay = OverlayItem.None;
		ForegroundWindowWatcher? foregroundWatcher = null;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			if (window.IsHidden) continue;
			var panel = window.PanelController;
			if (panel.Mode == IslandMode.Expanded)
			{
				if (widget && panel.CurrentPanel == CardPanel.Widgets)
					demand |= panel.StatsDetailsOpen ? StatsDemand.Details : StatsDemand.Overview;
			}
			else if (panel.OverlayActive)
			{
				// Each monitor can trim a different set of metrics to fit its width.
				overlay |= window.Renderer.OverlayStripPlan.Items;
				foregroundWatcher ??= window.ForegroundWatcher;
			}
			else if (computer && _idleFace.ShouldShow(window))
				demand |= window.IsSideDocked ? StatsDemand.Cpu : StatsDemand.ComputerFace;
		}
		overlay &= _settingsStore.Current.OverlayItems;
		demand |= OverlayDemand(overlay);
		int top = foregroundWatcher?.TopWindowProcessId ?? 0;
		int fullscreen = foregroundWatcher?.GetFullscreenProcessId() ?? 0;
		int game = foregroundWatcher?.ForegroundIsGame == true ? foregroundWatcher.ForegroundPid : 0;
		if (demand.HasFlag(StatsDemand.Gpu))
			_systemStatsReader.SetFocusProcessIds(top, fullscreen, game);
		_systemStatsReader.RequestSampleIfDue(statsVisible ? SystemStatsReader.VisiblePollIntervalSeconds
			: SystemStatsReader.BackgroundPollIntervalSeconds, demand);

		if (!OverlayStripMetrics.HasFrameMetrics(overlay))
		{
			_fpsCounterPermission.Stop();
			return;
		}
		_fpsCounterPermission.UpdateTrackedProcesses(top, fullscreen, game);
		_fpsCounterPermission.SetFrameTimeGraphEnabled((overlay & OverlayItem.Frametime) != 0);
		_fpsCounterPermission.EnsureTraceSession();
		_fpsCounterPermission.Tick();
	}

	private bool IsSamplingPaused()
	{
		if (_displayPower.IsDisplayOff)
			return true;
		long now = Environment.TickCount64;
		if (now >= _nextSessionCheckAt)
		{
			_nextSessionCheckAt = now + 500;
			_sessionLocked = SystemActionService.IsSessionLocked();
		}
		return _sessionLocked;
	}

	internal bool IsOverlayStripVisible()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var islandWindow = _islandWindows[i];
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
				return true;
		}
		return false;
	}

	internal bool IsStatsStripVisible()
	{
		if (IsOverlayStripVisible())
		{
			if (!OverlayStripMetrics.HasFrameMetrics(_settingsStore.Current.OverlayItems))
			{
				return OverlayStripMetrics.HasResourceMetrics(_settingsStore.Current.OverlayItems);
			}
			return true;
		}
		return false;
	}

	internal bool NeedsSystemStats()
	{
		return IsIdleOrStatsVisible() || _desktopWidgets.IsVisible(WidgetTiles.Stats);
	}

	internal bool IsIdleOrStatsVisible()
	{
		return (IdleFaceCatalog.IsComputerFace(_idleFace.Kind) && _idleFace.HasVisible()) ||
			(OverlayStripMetrics.HasResourceMetrics(_settingsStore.Current.OverlayItems) && IsOverlayStripVisible()) ||
			_widgets.IsWidgetPanelVisibleFor(WidgetTiles.Stats);
	}

	internal bool IsMediaVisibleWithMotionSetting(bool side)
	{
		if (!_media.Session.Snapshot.IsPlaying)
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

	public void Dispose()
	{
		_fpsCounterPermission.Dispose();
		_systemStatsReader.Dispose();
		_displayPower.Dispose();
	}
}
