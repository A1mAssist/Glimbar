using System;
using System.Linq;
using System.Threading;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly WidgetWakeSchedule _widgetWake = new();

	private void HandleDesktopWidgetResize(string widgetName, ResizeDrag drag)
	{
		if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var tile)) return;
		tile = WidgetTypeRules.ForDisplay(tile, _settings.ClockStyle);
		var widget = _settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		if (widget == null) return;
		int currentSize = WidgetSizeRules.ResolveSize(tile, widget.Size, _settings.DayClockSize);
		if (drag.First || !_desktopWidgetResizeSizes.TryGetValue(widgetName, out int startSize))
		{
			_desktopWidgetResizeSizes[widgetName] = currentSize;
			if (drag.First) AppLogger.Log($"Widgets: {widgetName} resized by its corner from {currentSize}%");
			return;
		}

		int size = WidgetSizeRules.ScaleSizeByDelta(tile, startSize, drag.Width, drag.Height, drag.Dx, drag.Dy, drag.Snap);
		if (currentSize == size) return;
		_pendingSettingsUpdates.Enqueue(settings => settings with
		{
			DesktopWidgets = settings.DesktopWidgets.Select(item => item.Tile == widgetName ? item with { Size = size } : item)
				.ToList().AsReadOnly()
		});
		InvalidateIsland();
	}

	private float GetDesktopWidgetSizeScale(string widgetName)
	{
		var widget = _settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		WidgetTiles tile = Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widgetName), out var parsed)
			? WidgetTypeRules.ForDisplay(parsed, _settings.ClockStyle)
			: WidgetTiles.None;
		return WidgetSizeRules.ScaleForPercent(tile, _widgetBaseScale,
			widget?.Size ?? WidgetTypeRules.DefaultSize(tile, _settings.DayClockSize));
	}

	private TilePicture? RenderDesktopWidgetTile(IslandWindow host, WidgetTiles tile, float? pixelScale = null,
		int? sizePercent = null, string? text = null, DateTimeOffset? timestamp = null)
	{
		var now = timestamp ?? DateTimeOffset.Now;
		float scale = pixelScale ?? GetWidgetTileScale(host);
		int size = sizePercent ?? WidgetTypeRules.DefaultSize(tile, _settings.DayClockSize);
		return tile switch
		{
			WidgetTiles.AnalogClock => host.Renderer.RenderAnalogClockPicture(now, scale, size, _settings.DayClockColor),
			WidgetTiles.PlainWeather => host.Renderer.RenderWeatherPicture(_weatherService.WeatherSnapshot, scale, size, _settings.DayClockColor),
			WidgetTiles.Text => host.Renderer.RenderTextPicture(text ?? GetDesktopWidgetLabel(null), scale, size),
			_ => host.Renderer.RenderDayClockPicture(now, scale, size, _settings.DayClockColor, _settings.DayClockStyle),
		};
	}

	// These pictures only change on invalidation. Keep the regular interval for a failed draw.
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

	internal sealed class WidgetWakeSchedule
	{
		private double _deadline = double.PositiveInfinity;
		private int _posted;

		internal void Fired() => Interlocked.Exchange(ref _posted, 1);

		internal int? ChangeDelay(double nextAt, double now)
		{
			// A one-shot can fire just before the deadline. Re-arm even when the deadline didn't change.
			if (nextAt == _deadline && Volatile.Read(ref _posted) == 0) return null;
			Interlocked.Exchange(ref _posted, 0);
			_deadline = nextAt;
			return double.IsFinite(nextAt) ? Math.Max(1, (int)Math.Ceiling((nextAt - now) * 1000)) : Timeout.Infinite;
		}
	}

	private void ScheduleWidgetRefresh(double nextAt)
	{
		if (_widgetWake.ChangeDelay(nextAt, _uptimeStopwatch.Elapsed.TotalSeconds) is not int delayMs) return;
		_widgetRefreshTimer ??= new Timer(_ =>
		{
			_widgetWake.Fired();
			if (TraceRenderLoop) Interlocked.Increment(ref _widgetTimerWakes);
			RedrawPrimaryIsland();
		}, null, Timeout.Infinite, Timeout.Infinite);
		_widgetRefreshTimer.Change(delayMs, Timeout.Infinite);
	}

	private void TrackDesktopWidgetPosition(string tile, (double X, double Y)? position)
	{
		string kind = NameTagStripper.StripTag(tile);
		if (kind != nameof(WidgetTiles.Battery) && kind != nameof(WidgetTiles.Proxy)) return;
		if (position is { } point)
		{
			float scale = GetDesktopWidgetSizeScale(tile);
			_desktopWidgetPressPositions[tile] = new SKPoint((float)(point.X / scale), (float)(point.Y / scale));
		}
		else _desktopWidgetPressPositions.TryRemove(tile, out _);
		_desktopWidgetInvalidationQueue.Enqueue(tile);
		InvalidateIsland();
	}
}
