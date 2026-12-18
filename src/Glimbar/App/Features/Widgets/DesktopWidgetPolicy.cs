using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App.Features.Widgets;

internal static class DesktopWidgetPolicy
{
	internal static bool UpdateWidgetDisplay(string key, float? scale, HashSet<string> hidden, Dictionary<string, float> scales)
	{
		if (!scale.HasValue) return hidden.Add(key);
		if (!hidden.Remove(key) && scales.TryGetValue(key, out float old) && old == scale.Value) return false;
		scales[key] = scale.Value;
		return true;
	}

	internal static bool RefreshOnChange(WidgetTiles tile, bool mediaPlaying, bool chroma) => tile switch
	{
		WidgetTiles.Text or WidgetTiles.DayClock or WidgetTiles.AnalogClock => true,
		WidgetTiles.MusicCover or WidgetTiles.MusicRecord => !mediaPlaying && !chroma,
		_ => false
	};

	internal static double GetWidgetRefreshSeconds(WidgetTiles tile, bool isTimerRunning, bool isMediaPlaying = false) => tile switch
	{
		WidgetTiles.MusicRecord when isMediaPlaying => 1.0 / 15,
		WidgetTiles.MusicCover when isMediaPlaying => 1,
		WidgetTiles.Timer when isTimerRunning => 1,
		WidgetTiles.Stats or WidgetTiles.DayClock or WidgetTiles.AnalogClock or WidgetTiles.Proxy => 1,
		WidgetTiles.Ping => 2,
		WidgetTiles.Clock => 5,
		WidgetTiles.Website or WidgetTiles.PlayTime or WidgetTiles.ScreenTime => 30,
		WidgetTiles.Countdown or WidgetTiles.Sun or WidgetTiles.Progress => 60,
		WidgetTiles.Currency or WidgetTiles.Air => 300,
		_ => 20
	};

	internal static (bool Draw, double NextAt) PlanWidgetRefresh(WidgetTiles tile, bool visible, bool timerRunning,
		bool mediaPlaying, bool chroma, double now, double? lastRendered)
	{
		if (!visible || tile == WidgetTiles.None) return (false, double.PositiveInfinity);
		double interval = GetWidgetRefreshSeconds(tile, timerRunning, mediaPlaying);
		if (chroma && !WidgetTypeRules.IsStandalone(tile)) interval = Math.Min(interval, 61.0 / 750.0);
		if (lastRendered is double last && now < last + interval) return (false, last + interval);
		return (true, now + interval);
	}

	internal static DesktopWidget ResizeAroundCentre(DesktopWidget widget, double width, double height,
		double ratio, int? size, WidgetRect? workArea)
	{
		double newWidth = width * ratio;
		double newHeight = height * ratio;
		double x = widget.X + (width - newWidth) / 2.0;
		double y = widget.Y + (height - newHeight) / 2.0;
		if (workArea is { } area)
		{
			x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - newWidth));
			y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - newHeight));
		}
		return widget with { Size = size, X = x, Y = y };
	}
}
