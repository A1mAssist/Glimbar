using System;
using System.Collections.Generic;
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
	private readonly Func<AppSettings> _settings;
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly Func<WidgetTiles, bool> _isDesktopWidgetVisible;
	private readonly Func<AppSettings, IReadOnlyList<WidgetTiles>> _enabledWidgetTiles;
	private readonly Func<IdleFaceKind> _idleFaceKind;
	private readonly Func<IslandWindow, bool> _shouldShowIdleFace;
	private readonly Func<bool> _isMediaPlaying;
	private readonly SystemStatsReader _systemStatsReader = new SystemStatsReader();
	private readonly FpsCounterPermission _fpsCounterPermission = new FpsCounterPermission();

	internal SystemStatsCoordinator(
		Func<AppSettings> settings,
		Func<IReadOnlyList<IslandWindow>> islandWindows,
		Func<WidgetTiles, bool> isDesktopWidgetVisible,
		Func<AppSettings, IReadOnlyList<WidgetTiles>> enabledWidgetTiles,
		Func<IdleFaceKind> idleFaceKind,
		Func<IslandWindow, bool> shouldShowIdleFace,
		Func<bool> isMediaPlaying)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_isDesktopWidgetVisible = isDesktopWidgetVisible;
		_enabledWidgetTiles = enabledWidgetTiles;
		_idleFaceKind = idleFaceKind;
		_shouldShowIdleFace = shouldShowIdleFace;
		_isMediaPlaying = isMediaPlaying;
	}

	internal StatsSnapshot Current => _systemStatsReader.Current;

	internal FrameTimeGraph? FrameTimes => _fpsCounterPermission.FrameTimes;

	internal float? GetSmoothedFps() => _fpsCounterPermission.GetSmoothedFps();

	internal void RequestSample(bool statsVisible)
	{
		_systemStatsReader.RequestSampleIfDue(statsVisible ? 0.1 : 0.9, NeedsGpuStats());
	}

	internal void UpdateSystemStats()
	{
		ForegroundWindowWatcher? foregroundWatcher = null;
		foreach (IslandWindow islandWindow in _islandWindows())
		{
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
			{
				foregroundWatcher = islandWindow.ForegroundWatcher;
				break;
			}
		}
		_systemStatsReader.SetFocusProcessIds(foregroundWatcher?.TopWindowProcessId ?? 0, foregroundWatcher?.GetFullscreenProcessId() ?? 0, (foregroundWatcher != null && foregroundWatcher.ForegroundIsGame) ? foregroundWatcher.ForegroundPid : 0);
		AppSettings settings = _settings();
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

	internal bool IsOverlayStripVisible()
	{
		foreach (IslandWindow islandWindow in _islandWindows())
		{
			if (!islandWindow.IsHidden && islandWindow.PanelController.OverlayActive)
				return true;
		}
		return false;
	}

	internal bool IsStatsStripVisible()
	{
		if (IsOverlayStripVisible())
		{
			if (!OverlayStripMetrics.HasFrameMetrics(_settings().OverlayItems))
			{
				return OverlayStripMetrics.HasResourceMetrics(_settings().OverlayItems);
			}
			return true;
		}
		return false;
	}

	internal bool NeedsSystemStats()
	{
		return IsIdleOrStatsVisible() || _isDesktopWidgetVisible(WidgetTiles.Stats);
	}

	internal bool NeedsGpuStats()
	{
		if (_isDesktopWidgetVisible(WidgetTiles.Stats))
			return true;
		AppSettings settings = _settings();
		if ((settings.OverlayItems & OverlayItem.Gpu) != 0 && IsOverlayStripVisible())
			return true;
		bool statsWidgetEnabled = false;
		foreach (WidgetTiles widget in _enabledWidgetTiles(settings))
		{
			if (widget == WidgetTiles.Stats)
			{
				statsWidgetEnabled = true;
				break;
			}
		}
		foreach (IslandWindow islandWindow in _islandWindows())
		{
			if (islandWindow.IsHidden)
				continue;
			var panel = islandWindow.PanelController;
			if (panel.Mode == IslandMode.Expanded && panel.CurrentPanel == CardPanel.Widgets && statsWidgetEnabled)
				return true;
		}
		return false;
	}

	internal bool IsIdleOrStatsVisible()
	{
		if (IdleFaceCatalog.IsComputerFace(_idleFaceKind()))
		{
			foreach (IslandWindow islandWindow in _islandWindows())
			{
				if (_shouldShowIdleFace(islandWindow))
					return true;
			}
		}
		AppSettings settings = _settings();
		bool statsWidgetEnabled = false;
		foreach (WidgetTiles widget in _enabledWidgetTiles(settings))
		{
			if (widget == WidgetTiles.Stats)
			{
				statsWidgetEnabled = true;
				break;
			}
		}
		bool resourceMetrics = OverlayStripMetrics.HasResourceMetrics(settings.OverlayItems);
		foreach (IslandWindow islandWindow in _islandWindows())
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

	internal bool IsMediaVisibleWithMotionSetting(bool side)
	{
		if (!_isMediaPlaying())
		{
			return false;
		}
		foreach (IslandWindow item in _islandWindows())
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
	}
}
