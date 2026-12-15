using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly List<TaskbarOverlayController> _chromaTaskbars = new();
	private double GetAnimationClockFrameIntervalSeconds()
	{
		if (!global::Glimbar.Core.Media.Lyrics.PerformanceProfile.IsLowRefreshProfile(_settings.Motion, IsOnBatteryPower()))
		{
			return 1.0 / 30.0;
		}
		return 0.05;
	}

	private double GetNextAnimationIntervalSeconds()
	{
		if (!IsMediaVisibleWithMotionSetting(false) && !_islandWindows.Any((IslandWindow islandWindow) => !islandWindow.IsHidden && islandWindow.Renderer.NeedsAnimationFrame))
		{
			if (!_chromaActive || _chromaOnIslandOrBar)
			{
				return GetAnimationClockFrameIntervalSeconds();
			}
			return 1.0 / 12.0;
		}
		return GetScrollAwareFrameIntervalSeconds();
	}

	private void TickAnimationClock(double nowSeconds)
	{
		_chromaActive = (_chromaOnIslandOrBar = (_chromaOnDesktopWidgets = false));
		if (_islandWindows.Count == 0 || IslandWindow.Renderer.Theme.Chroma is null)
		{
			return;
		}
		IslandClock.SetPaused(IslandWindow.PanelController.ReduceMotion);
		IslandClock.FrameIntervalSeconds = GetAnimationClockFrameIntervalSeconds();
		if (IslandClock.IsPaused())
		{
			return;
		}
		if (nowSeconds >= _nextChromaPauseCheckAt)
		{
			_nextChromaPauseCheckAt = nowSeconds + 2.0;
			_chromaPaused = SystemActionService.IsSessionLocked();
		}
		if (_chromaPaused)
		{
			return;
		}
		var list = _chromaTaskbars;
		list.Clear();
		foreach (TaskbarOverlayController overlay in GetTaskbarOverlays())
			if (overlay.IsVisibleOrRevealing() && !overlay.IsHidden()) list.Add(overlay);
		bool shownIsland = false;
		if (list.Count == 0)
			foreach (IslandWindow islandWindow in _islandWindows)
				if (!islandWindow.IsHidden && !islandWindow.IsFullscreenOrGame) { shownIsland = true; break; }
		_chromaOnIslandOrBar = list.Count > 0 || shownIsland;
		_chromaOnDesktopWidgets = _desktopLayout.HasBackdropTiles;
		_chromaActive = _chromaOnIslandOrBar || _chromaOnDesktopWidgets;
		if (list.Count == 0 || nowSeconds < _nextChromaFrameAt - 0.002)
		{
			return;
		}
		_nextChromaFrameAt = Math.Max(_nextChromaFrameAt + GetAnimationClockFrameIntervalSeconds(), nowSeconds);
		foreach (TaskbarOverlayController item in list)
		{
			item.NeedsRedraw = true;
		}
	}

	private double GetScrollAwareFrameIntervalSeconds()
	{
		if (!IslandWindow.ScrollPhysics.IsThrottled())
		{
			return global::Glimbar.Core.Media.Lyrics.PerformanceProfile.GetFrameInterval(_settings.Motion, HasVisibleFullscreenIsland());
		}
		return Math.Max(global::Glimbar.Core.Media.Lyrics.PerformanceProfile.GetFrameInterval(_settings.Motion, HasVisibleFullscreenIsland()), 1.0 / 30.0);
	}

	private bool HasVisibleFullscreenIsland()
	{
		return _islandWindows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame && !islandWindow.IsHidden);
	}

	private bool HasForegroundFullscreenContent()
	{
		return _islandWindows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame && islandWindow.ForegroundWatcher.IsForegroundGameOrWindowOwner());
	}

	private bool IsOnBatteryPower()
	{
		PowerSnapshot powerSnapshot = _powerStatusMonitor.Snapshot;
		if (powerSnapshot.HasBattery)
		{
			return !powerSnapshot.OnAc;
		}
		return false;
	}
}
