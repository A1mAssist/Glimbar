using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class WidgetPainter(IIslandPaintContext context, IslandPainters painters) : WidgetPainterBase(context)
{
	private const int WidgetSurfaceLimit = 4;
	private readonly IslandPainters _painters = painters;
	private WidgetArrangement? _widgetArrangement;
	private (float Left, float Top, float Width, float RowHeight, int Visible) _widgetGrid;
	private double _widgetPanelOpenedAt = double.NegativeInfinity;
	private double _lastWidgetFrameAt = double.NegativeInfinity;
	private DesktopView? _desktopView;
	private readonly Dictionary<(int Width, int Height, SKPixelGeometry Stripes), SKSurface> _stripedSurfaceCache = new();

	internal SKPointI WidgetOrigin { get; set; }

	internal GlassBackdrop? WidgetBackdrop { get; set; }

	internal WidgetArrangement GetWidgetArrangement(IReadOnlyList<WidgetTiles> tiles, SKRect bounds)
	{
		float rowHeight = (Context.Metrics.WidgetsHeight - 12f - 28f - 8f) / 2f;
		// The empty list renders one placeholder slot, so cache the number of input tiles.
		int visible = Math.Min(tiles.Count, WidgetListNormalizer.MaxTiles);
		var grid = (bounds.Left, bounds.Top, bounds.Width, rowHeight, visible);
		// The caller can replace or reorder the list in place. Compare its visible slots by value.
		if (_widgetArrangement is { } layout && _widgetGrid == grid)
		{
			int i = 0;
			while (i < visible && layout.Slots[i].Tile == tiles[i]) i++;
			if (i == visible) return layout;
		}
		_widgetArrangement = WidgetArrangementBuilder.BuildFromList(tiles, bounds.Left + 16f, bounds.Top + 28f, bounds.Width - 32f, rowHeight, 8f, 42f);
		_widgetGrid = grid;
		return _widgetArrangement;
	}

	internal void DrawWidgetsPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now, bool statsDetailsOpen)
	{
		if (content.Reminders.Open)
		{
			_painters.Reminders.DrawPanel(canvas, bounds, new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f), opacity, content.Reminders);
			return;
		}
		if (statsDetailsOpen)
		{
			var inset = SKRect.Create(bounds.Left + 16f, bounds.Top + 28f, bounds.Width - 32f, _metrics.WidgetsHeight - 40f);
			_painters.Stats.Draw(canvas, inset, opacity, content, details: true);
		}
		else
			DrawWidgetGrid(canvas, bounds, opacity, content, now);
		if (content.Ticker.Count > 0 || content.TickerStatus.Length > 0)
			_painters.Ticker.Draw(canvas, bounds, opacity, content);
		_painters.FocusTimer.DrawCompletionConfetti(canvas, opacity);
	}

	private void DrawWidgetGrid(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		WidgetArrangement arrangement = GetWidgetArrangement(content.Widgets, bounds);
		SKPoint? pointer = GetPanelPointer();
		if (_animationClock - _lastWidgetFrameAt > 0.5)
		{
			_widgetPanelOpenedAt = _animationClock;
		}
		_lastWidgetFrameAt = _animationClock;
		for (int i = 0; i < arrangement.Slots.Count; i++)
		{
			WidgetSlot slot = arrangement.Slots[i];
			SKRect tileBounds = SKRect.Create(slot.Box.X, slot.Box.Y, slot.Box.Width, slot.Box.Height);
			var hit = slot.Tile == WidgetTiles.Stats ? IslandHit.StatsOpen : IslandHit.WidgetSettings;
			float hoverAlpha = GetHitAlpha(hit, IsPointInRect(pointer, tileBounds), (int)slot.Tile);
			_fillPaint.Color = _subtleWhite.WithAlpha((byte)((20f + 10f * hoverAlpha) * opacity));
			DrawRoundRect(canvas, tileBounds, ScaleByPanelFactor(16f), _fillPaint);
			RegisterHit(hit, tileBounds, (int)slot.Tile);
			DrawWidgetContent(canvas, slot.Tile, tileBounds, opacity, content, now, pointer);
		}
		_painters.Reminders.DrawDial(canvas, arrangement.DialX, arrangement.DialY, opacity, content.Reminders);
	}

	private void DrawWidgetContent(SKCanvas canvas, WidgetTiles tile, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now, SKPoint? pointer)
	{
		switch (WidgetTypeRules.ForDisplay(tile, content.Extras.ClockStyle))
		{
			case WidgetTiles.Date:
				_painters.Calendar.DrawCalendarWidget(canvas, bounds, opacity, content, now);
				break;
			case WidgetTiles.Timer:
				_painters.FocusTimer.Draw(canvas, bounds, opacity, content, pointer);
				break;
			case WidgetTiles.Weather:
				_painters.Weather.DrawWeatherWidget(canvas, bounds, opacity, content.Weather, _widgetPanelOpenedAt);
				break;
			case WidgetTiles.Stats:
				_painters.Stats.Draw(canvas, bounds, opacity, content);
				break;
			case WidgetTiles.Clock:
				{
					IReadOnlyList<ClockCity>? cities = content.Extras.Cities;
					if (cities != null && cities.Count > 1)
					{
						_painters.Clock.DrawMultiCityWidget(canvas, bounds, opacity, cities, now,
							_widgetGrid.Visible == WidgetListNormalizer.MaxTiles);
					}
					else
					{
						_painters.Clock.DrawWorldWidget(canvas, bounds, opacity, content.Extras, now);
					}
					break;
				}
			case WidgetTiles.Todo:
				_painters.Todo.Draw(canvas, bounds, opacity, content.Extras, pointer, _desktopView);
				break;
			case WidgetTiles.Photos:
				_painters.Photo.Draw(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Battery:
				_painters.Battery.Draw(canvas, bounds, opacity, content, pointer);
				break;
			case WidgetTiles.DayClock:
				_painters.Calendar.DrawDayClockWidget(canvas, bounds, opacity, now);
				break;
			case WidgetTiles.AnalogClock:
				_painters.Clock.DrawAnalogWidget(canvas, bounds, opacity, now);
				break;
			case WidgetTiles.PlainWeather:
				_painters.Weather.DrawPlainWeatherWidget(canvas, bounds, opacity, content.Weather);
				break;
			case WidgetTiles.Text:
				_painters.Text.Draw(canvas, bounds, opacity, content.Extras.Words);
				break;
			case WidgetTiles.Note:
				_painters.Note.Draw(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Countdown:
				_painters.Calendar.DrawCountdownWidget(canvas, bounds, opacity, content.Extras, now);
				break;
			case WidgetTiles.Calculator:
				_painters.Calculator.Draw(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Currency:
				_painters.Currency.Draw(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Website:
				_painters.Network.DrawWebsiteStatus(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Ping:
				_painters.Network.DrawPing(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.PlayTime:
				_painters.AppTime.DrawGames(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.ScreenTime:
				_painters.AppTime.Draw(canvas, bounds, opacity, content.Extras);
				break;
			case WidgetTiles.Air:
				_painters.Weather.DrawAirQualityTile(canvas, bounds, opacity, content.Weather);
				break;
			case WidgetTiles.Sun:
				_painters.Weather.DrawSunTimesTile(canvas, bounds, opacity, content.Weather, now);
				break;
			case WidgetTiles.Progress:
				_painters.Calendar.DrawTimeProgressWidget(canvas, bounds, opacity, now);
				break;
			case WidgetTiles.MusicCover:
				Context.DrawMusicWidgetTile(canvas, bounds, opacity, WidgetTiles.MusicCover);
				break;
			case WidgetTiles.MusicRecord:
				Context.DrawMusicWidgetTile(canvas, bounds, opacity, WidgetTiles.MusicRecord);
				break;
			case WidgetTiles.Proxy:
				_painters.Proxy.DrawWidget(canvas, bounds, opacity, content.Proxy,
					content.ProxyListOpen, content.ProxyScroll, pointer, Context);
				break;
			default:
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Pick widgets in Settings > Widgets"), _captionFont, bounds.Width - 24f), bounds.MidX, bounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
				break;
		}
	}

	internal SKSize GetDefaultWidgetSize()
	{
		const float gap = 8f;
		return new SKSize((Context.Metrics.ExpandedWidth - 32f - gap) / 2f, (Context.Metrics.WidgetsHeight - 12f - 28f - gap) / 2f);
	}

	internal SKSize GetWidgetSize(WidgetTiles tile, int todoCount)
	{
		if (IslandRenderer.GetMusicWidgetTileSize(tile) is { } musicSize)
			return musicSize;
		if (tile == WidgetTiles.Proxy)
			return ProxyPainter.WidgetSize;
		var size = GetDefaultWidgetSize();
		return tile == WidgetTiles.Todo ? new SKSize(size.Width, WidgetRowMetrics.GetListHeight(size.Height, todoCount)) : size;
	}

	internal TilePicture? RenderWidgetPicture(WidgetTiles tile, PanelContent content, DateTimeOffset now,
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
		List<TileHit> hits = [];
		var previousDesktop = _desktopView;
		_desktopView = desktop;
		try
		{
			using (Context.BeginWidgetTileRender(content.TimerNow, hits, sizeScale))
			{
				var bounds = SKRect.Create(size.Width, size.Height);
				PaintWidgetBase(surface, info, bounds, pixelScale * sizeScale);
				DrawTileContent(canvas, tile, content, now, bounds,
					tile is WidgetTiles.Battery or WidgetTiles.Proxy ? desktop?.Hover : null);
				DrawWidgetBorder(canvas, bounds);
			}
		}
		finally
		{
			_desktopView = previousDesktop;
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

	internal void ClearWidgetSurfaceCache()
	{
		foreach (var surface in _stripedSurfaceCache.Values) surface.Dispose();
		_stripedSurfaceCache.Clear();
	}

	internal static TilePicture? RenderTileSurface(ref SKSurface? surface, float width, float height,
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

	internal void ResetTileCaches(bool releaseSurfaces)
	{
		if (!releaseSurfaces) return;
		_widgetShadowPaint?.Dispose();
		_widgetShadowPaint = null;
		_backgroundCopyPaint?.Dispose();
		_backgroundCopyPaint = null;
		foreach (var entry in _widgetBackgrounds) entry.Value.Image?.Dispose();
		_widgetBackgrounds.Clear();
	}

	internal override void ResetCaches(bool releaseSurfaces) => ResetTileCaches(releaseSurfaces);

	internal override void DisposeResources()
	{
		ResetTileCaches(true);
		ClearWidgetSurfaceCache();
		ClearChromaImageCache();
		_widgetFlowPaint?.Dispose();
		_widgetFlowPaint = null;
		_widgetFlowSurfacePaint?.Dispose();
		_widgetFlowSurfacePaint = null;
		_widgetFlowSurface?.Dispose();
		_widgetFlowSurface = null;
		_widgetAcrylicPaint?.Dispose();
		_widgetAcrylicPaint = null;
		_widgetAcrylicFilter?.Dispose();
		_widgetAcrylicFilter = null;
	}
}
