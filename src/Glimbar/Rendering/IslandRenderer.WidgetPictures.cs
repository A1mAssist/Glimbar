using System;
using System.Collections.Generic;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private const int WidgetSurfaceLimit = 4;

	public SKSize GetDefaultWidgetSize()
	{
		const float gap = 8f;
		return new SKSize((_metrics.ExpandedWidth - 32f - gap) / 2f, (_metrics.WidgetsHeight - 12f - 28f - gap) / 2f);
	}

	public SKSize GetWidgetSize(WidgetTiles tile, int todoCount)
	{
		if (GetMusicWidgetSize(tile) is { } musicSize)
			return musicSize;
		if (tile == WidgetTiles.Proxy)
			return ProxyPainter.WidgetSize;
		var size = GetDefaultWidgetSize();
		return tile == WidgetTiles.Todo ? new SKSize(size.Width, WidgetRowMetrics.GetListHeight(size.Height, todoCount)) : size;
	}

	public TilePicture? RenderTextPicture(string text, float pixelScale, int sizePercent) =>
		_painters.Text.RenderPicture(text, pixelScale, sizePercent);

	public TilePicture? RenderAnalogClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor) =>
		_painters.Clock.RenderAnalogClockPicture(now, deviceScale, sizePercent, inkColor);

	public TilePicture? RenderDayClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor, string style = "classic") =>
		_painters.Calendar.RenderDayClockPicture(now, deviceScale, sizePercent, inkColor, style);

	public static string GetWeatherPictureKey(WeatherSnapshot weather) => WeatherPainter.GetWeatherPictureKey(weather);

	private static GlimbarIcon GetWeatherGlyph(WeatherIcon icon) => WeatherPainter.GetWeatherGlyph(icon);

	public TilePicture? RenderWeatherPicture(WeatherSnapshot weather, float deviceScale, int sizePercent, string inkColor) =>
		_painters.Weather.RenderWeatherPicture(weather, deviceScale, sizePercent, inkColor);

	public TilePicture? RenderWidgetPicture(WidgetTiles tile, PanelContent content, DateTimeOffset now,
		float pixelScale, float sizeScale = 1f, DesktopView? desktop = null)
	{
		var size = desktop.HasValue || tile == WidgetTiles.Proxy
			? GetWidgetSize(tile, content.Extras.Todos?.Count ?? 0)
			: GetDefaultWidgetSize();
		if (tile == WidgetTiles.Proxy && !desktop.HasValue)
			content = content with { ProxyListOpen = false, ProxyScroll = 0 };
		float widthDip = size.Width * sizeScale;
		float heightDip = size.Height * sizeScale;
		var info = TileImageInfo(widthDip, heightDip, pixelScale);
		bool opaque = Theme.Glass ? WidgetBackdrop != null : Theme.Pill.Alpha == byte.MaxValue;
		var surface = GetOrCreateWidgetSurface(info, opaque ? DisplayPixelGeometry.Current : SKPixelGeometry.Unknown);
		if (surface == null) return null;

		var canvas = surface.Canvas;
		int savedCanvas = canvas.Save();
		int firstHit = _hitRegions.Count;
		var previousPointer = Pointer;
		var previousDesktop = _desktopView;
		bool previousLight = _lightSurface;
		bool wasRenderingWidget = _renderingWidget;
		double previousClock = _animationClock;
		List<TileHit> hits = [];
		try
		{
			ApplyThemePalette(Theme);
			Pointer = null;
			_renderingWidget = true;
			_desktopView = desktop;
			_animationClock = Math.Max(previousClock, content.TimerNow);
			var bounds = SKRect.Create(size.Width, size.Height);
			PaintWidgetBase(surface, info, bounds, pixelScale * sizeScale);
			DrawTileContent(canvas, tile, content, now, bounds,
				tile is WidgetTiles.Battery or WidgetTiles.Proxy ? desktop?.Hover : null);
			DrawWidgetBorder(canvas, bounds);

			// The host hit-tests in desktop DIPs. Monitor DPI applies only to the pixel buffer.
			for (int i = firstHit; i < _hitRegions.Count; i++)
			{
				var (hit, rect) = _hitRegions[i];
				hits.Add(new TileHit(hit, new SKRect(rect.Left * sizeScale, rect.Top * sizeScale,
					rect.Right * sizeScale, rect.Bottom * sizeScale)));
			}
		}
		finally
		{
			_lightSurface = previousLight;
			_renderingWidget = wasRenderingWidget;
			_desktopView = previousDesktop;
			Pointer = previousPointer;
			_animationClock = previousClock;
			if (_hitRegions.Count > firstHit)
				_hitRegions.RemoveRange(firstHit, _hitRegions.Count - firstHit);
			canvas.RestoreToCount(savedCanvas);
		}
		return TilePicture.ReadFrom(surface, info, widthDip, heightDip, hits);
	}

	private void DrawTileContent(SKCanvas canvas, WidgetTiles tile, PanelContent content, DateTimeOffset now,
		SKRect bounds, SKPoint? hover)
	{
		if (!Theme.Glass || Theme.Acrylic || WidgetBackdrop == null)
		{
			DrawWidgetContent(canvas, tile, bounds, 1f, content, now, hover);
			return;
		}
		if (_widgetShadowPaint == null)
		{
			using var shadow = SKImageFilter.CreateDropShadow(0, 0.8f, 1.6f, 1.6f, new SKColor(0, 0, 0, 140));
			_widgetShadowPaint = new SKPaint { ImageFilter = shadow };
		}
		canvas.SaveLayer(_widgetShadowPaint);
		DrawWidgetContent(canvas, tile, bounds, 1f, content, now, hover);
		canvas.Restore();
	}

	private static SKImageInfo TileImageInfo(float width, float height, float scale) => new(
		Math.Max(1, (int)MathF.Ceiling(width * scale)), Math.Max(1, (int)MathF.Ceiling(height * scale)),
		SKColorType.Bgra8888, SKAlphaType.Premul);

	private SKSurface? GetOrCreateWidgetSurface(SKImageInfo info, SKPixelGeometry stripes)
	{
		var key = (info.Width, info.Height, stripes);
		if (_stripedSurfaceCache.TryGetValue(key, out var cached)) return cached;
		if (_stripedSurfaceCache.Count >= WidgetSurfaceLimit) ClearWidgetSurfaceCache();
		using var properties = new SKSurfaceProperties(stripes);
		var surface = SKSurface.Create(info, properties);
		if (surface != null) _stripedSurfaceCache.Add(key, surface);
		return surface;
	}

	private void ClearWidgetSurfaceCache()
	{
		foreach (var surface in _stripedSurfaceCache.Values) surface.Dispose();
		_stripedSurfaceCache.Clear();
	}

	private static TilePicture? RenderTileToReusableSurface(ref SKSurface? surface, float width, float height,
		float scale, Action<SKCanvas> draw)
	{
		var info = TileImageInfo(width, height, scale);
		if (surface == null || surface.Canvas.DeviceClipBounds.Width != info.Width || surface.Canvas.DeviceClipBounds.Height != info.Height)
		{
			surface?.Dispose();
			surface = SKSurface.Create(info);
			if (surface == null) return null;
		}
		var canvas = surface.Canvas;
		canvas.Clear(new SKColor(0, 0, 0, 1));
		int saved = canvas.Save();
		try
		{
			canvas.Scale(scale);
			draw(canvas);
		}
		finally
		{
			canvas.RestoreToCount(saved);
		}
		return TilePicture.ReadFrom(surface, info, info.Width / scale, info.Height / scale, []);
	}

	private void ResetTileCaches(bool releaseSurfaces)
	{
		if (!releaseSurfaces) return;
		_widgetShadowPaint?.Dispose();
		_backgroundCopyPaint?.Dispose();
		foreach (var entry in _widgetBackgrounds) entry.Value.Image?.Dispose();
		_widgetBackgrounds.Clear();
	}

	private SKColor ResolveTileInkColor(string preset) =>
		DatePartFormatter.ResolveHexColor(preset) is { } hex && SKColor.TryParse(hex, out var color) ? color : GetAccentColor();
}
