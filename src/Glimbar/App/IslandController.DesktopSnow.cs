using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private Func<IReadOnlyList<SnowLedge>>? _getSnowLedges;
	private Func<IReadOnlyList<SnowBar>>? _getSnowBars;

	private bool ShouldRunDesktopSnow()
	{
		if (_islandWindows.Count > 0 && LightGarlandPainter.IsChristmasTheme(IslandWindow.Renderer.Theme) && _settings.DesktopSnow)
		{
			return true;
		}
		return false;
	}

	private void TickSnow(double nowSeconds)
	{
		bool shouldRun = ShouldRunDesktopSnow();
		WindowServices.Widgets.SetWidgetsHidden(shouldRun && !SnowRenderer.SkipWidgetTrackingForTesting);
		try
		{
			_snowSimulation.Tick(shouldRun, _islandWindows.Count > 0 && IslandWindow.PanelController.ReduceMotion, nowSeconds,
				_getSnowLedges ??= BuildSnowLedges, _getSnowBars ??= BuildSnowBars);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Desktop snow: " + exception.Message);
		}
	}

	private IReadOnlyList<SnowLedge> BuildSnowLedges()
	{
		List<(string Tile, nint Window, NativeRect Rect)> tileWindows = WindowServices.Widgets.GetVisibleTileWindows();
		List<SnowLedge> ledges = new List<SnowLedge>(tileWindows.Count);
		foreach (var (tile, windowHandle, tileBounds) in tileWindows)
		{
			if (!global::Glimbar.Core.Formatting.WidgetTypeRules.IsStandalone(global::Glimbar.Core.Widgets.Data.NameTagStripper.StripTag(tile), _settings.ClockStyle))
			{
				ledges.Add(new SnowLedge(windowHandle, tileBounds, 16f * GetDesktopWidgetSizeScale(tile) * GetWidgetPixelScale(tile)));
			}
		}
		return ledges;
	}

	private IReadOnlyList<SnowBar> BuildSnowBars()
	{
		List<SnowBar> list = new List<SnowBar>();
		foreach (TaskbarOverlayController overlay in GetTaskbarOverlays())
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
		}
		return list.AsReadOnly();
	}

	private uint GetSnowFrameDelayMs(double nowSeconds)
	{
		if (!_snowSimulation.IsAnimating)
		{
			return uint.MaxValue;
		}
		return (uint)Math.Clamp(Math.Ceiling((_snowSimulation.GetNextFrameTimeSeconds() - nowSeconds) * 1000.0), 0.0, 1000.0);
	}
}
