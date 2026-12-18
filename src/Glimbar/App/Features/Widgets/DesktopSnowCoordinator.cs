using System;
using System.Collections.Generic;
using Glimbar.App.Runtime;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Widgets;

internal sealed class DesktopSnowCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly WidgetWindowManager _widgets;
	private readonly Action<Action<TaskbarOverlayController>> _forEachTaskbarOverlay;
	private readonly Func<string, float> _getDesktopWidgetSizeScale;
	private readonly Func<string, float> _getWidgetPixelScale;
	private readonly SnowSimulation _snowSimulation;

	private Func<IReadOnlyList<SnowLedge>>? _getSnowLedges;
	private Func<IReadOnlyList<SnowBar>>? _getSnowBars;

	internal DesktopSnowCoordinator(
		RuntimeSettingsStore settingsStore,
		Func<IReadOnlyList<IslandWindow>> islandWindows,
		WidgetWindowManager widgets,
		Action<Action<TaskbarOverlayController>> forEachTaskbarOverlay,
		Func<string, float> getDesktopWidgetSizeScale,
		Func<string, float> getWidgetPixelScale)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_widgets = widgets;
		_forEachTaskbarOverlay = forEachTaskbarOverlay;
		_getDesktopWidgetSizeScale = getDesktopWidgetSizeScale;
		_getWidgetPixelScale = getWidgetPixelScale;
		_snowSimulation = new SnowSimulation(() => widgets.RefreshWidgetTopmost(), hwnd => widgets.IsOwnedTileWindow(hwnd));
	}

	internal bool IsAnimating => _snowSimulation.IsAnimating;

	internal bool ShouldRun()
	{
		var windows = _islandWindows();
		if (windows.Count > 0 && LightGarlandPainter.IsChristmasTheme(windows[0].Renderer.Theme) && _settingsStore.Current.DesktopSnow)
		{
			return true;
		}
		return false;
	}

	internal void Tick(double nowSeconds)
	{
		var windows = _islandWindows();
		bool shouldRun = ShouldRun();
		_widgets.SetWidgetsHidden(shouldRun && !SnowRenderer.SkipWidgetTrackingForTesting);
		try
		{
			_snowSimulation.Tick(shouldRun, windows.Count > 0 && windows[0].PanelController.ReduceMotion, nowSeconds,
				_getSnowLedges ??= BuildSnowLedges, _getSnowBars ??= BuildSnowBars);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Desktop snow: " + exception.Message);
		}
	}

	private IReadOnlyList<SnowLedge> BuildSnowLedges()
	{
		List<(string Tile, nint Window, NativeRect Rect)> tileWindows = _widgets.GetVisibleTileWindows();
		List<SnowLedge> ledges = new List<SnowLedge>(tileWindows.Count);
		foreach (var (tile, windowHandle, tileBounds) in tileWindows)
		{
			if (!WidgetTypeRules.IsStandalone(NameTagStripper.StripTag(tile), _settingsStore.Current.ClockStyle))
			{
				ledges.Add(new SnowLedge(windowHandle, tileBounds, 16f * _getDesktopWidgetSizeScale(tile) * _getWidgetPixelScale(tile)));
			}
		}
		return ledges;
	}

	private IReadOnlyList<SnowBar> BuildSnowBars()
	{
		List<SnowBar> list = new List<SnowBar>();
		_forEachTaskbarOverlay(overlay =>
		{
			NativeRect monitorBounds = overlay.MonitorBounds;
			IslandSide islandSide = overlay.IslandSide;
			SKRectI? sKRectI = overlay.GetVisibleBarBounds();
			NativeRect? barBounds;
			if (sKRectI.HasValue)
			{
				SKRectI valueOrDefault = sKRectI.GetValueOrDefault();
				barBounds = new NativeRect
				{
					Left = valueOrDefault.Left,
					Top = valueOrDefault.Top,
					Right = valueOrDefault.Right,
					Bottom = valueOrDefault.Bottom
				};
			}
			else
			{
				barBounds = null;
			}
			list.Add(new SnowBar(monitorBounds, islandSide, barBounds));
		});
		return list.AsReadOnly();
	}

	internal uint GetFrameDelayMs(double nowSeconds)
	{
		if (!_snowSimulation.IsAnimating)
		{
			return uint.MaxValue;
		}
		return (uint)Math.Clamp(Math.Ceiling((_snowSimulation.GetNextFrameTimeSeconds() - nowSeconds) * 1000.0), 0.0, 1000.0);
	}

	public void Dispose()
	{
		try
		{
			_snowSimulation.Dispose();
		}
		catch (Exception snowError)
		{
			AppLogger.Log("Desktop snow: " + snowError.Message);
		}
	}
}
