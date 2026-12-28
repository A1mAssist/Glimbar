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

	internal void RequestSample(bool statsVisible)
	{
		if (IsSamplingPaused())
			return;
		bool widget = _desktopWidgets.IsVisible(WidgetTiles.Stats) || _widgets.IsWidgetPanelVisibleFor(WidgetTiles.Stats);
		var overlay = !widget && IsOverlayStripVisible() ? _settingsStore.Current.OverlayItems : default;
		_systemStatsReader.RequestSampleIfDue(statsVisible ? 0.1 : 0.9,
			includeGpu: widget || (overlay & OverlayItem.Gpu) != 0,
			includeCpuTemperature: widget || (overlay & OverlayItem.Cpu) != 0 ||
				(IdleFaceCatalog.IsComputerFace(_idleFace.Kind) && _idleFace.HasVisible()));
	}

	internal void UpdateSystemStats()
	{
		if (IsSamplingPaused())
		{
			_fpsCounterPermission.Stop();
			return;
		}
		ForegroundWindowWatcher? foregroundWatcher = null;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var islandWindow = _islandWindows[i];
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
			{
				foregroundWatcher = islandWindow.ForegroundWatcher;
				break;
			}
		}
		_systemStatsReader.SetFocusProcessIds(foregroundWatcher?.TopWindowProcessId ?? 0, foregroundWatcher?.GetFullscreenProcessId() ?? 0, (foregroundWatcher != null && foregroundWatcher.ForegroundIsGame) ? foregroundWatcher.ForegroundPid : 0);
		AppSettings settings = _settingsStore.Current;
		if (foregroundWatcher == null || !OverlayStripMetrics.HasFrameMetrics(settings.OverlayItems))
		{
			_fpsCounterPermission.Stop();
			return;
		}
		_fpsCounterPermission.UpdateTrackedProcesses(foregroundWatcher.TopWindowProcessId, foregroundWatcher.GetFullscreenProcessId(), foregroundWatcher.ForegroundIsGame ? foregroundWatcher.ForegroundPid : 0);
		_fpsCounterPermission.SetFrameTimeGraphEnabled(settings.OverlayFrametime);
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
