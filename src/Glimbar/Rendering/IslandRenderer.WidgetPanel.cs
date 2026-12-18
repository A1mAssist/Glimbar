using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private WidgetArrangement? _widgetArrangement;
	private (float Left, float Top, float Width, float RowHeight, int Visible) _widgetGrid;

	internal WidgetArrangement GetWidgetArrangement(IReadOnlyList<WidgetTiles> tiles, SKRect bounds)
	{
		float rowHeight = (_metrics.WidgetsHeight - 12f - 28f - 8f) / 2f;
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

	private void DrawWidgetsPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, DateTimeOffset now)
	{
		if (content.Reminders.Open)
		{
			_painters.Reminders.DrawPanel(canvas, bounds, new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f), opacity, content.Reminders);
			return;
		}
		float tickerHeight = ((content.Ticker.Count > 0 || content.TickerStatus.Length > 0) ? _metrics.TickerStripHeight : 0f);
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
			float hoverAlpha = GetHitAlpha(IslandHit.WidgetSettings, IsPointInRect(pointer, tileBounds), (int)slot.Tile);
			_fillPaint.Color = SubtleWhite.WithAlpha((byte)((20f + 10f * hoverAlpha) * opacity));
			DrawRoundRect(canvas, tileBounds, ScaleByPanelFactor(16f), _fillPaint);
			RegisterHit(IslandHit.WidgetSettings, tileBounds, (int)slot.Tile);
			DrawWidgetContent(canvas, slot.Tile, tileBounds, opacity, content, now, pointer);
		}
		_painters.Reminders.DrawDial(canvas, arrangement.DialX, arrangement.DialY, opacity, content.Reminders);
		if (tickerHeight > 0f)
		{
			_painters.Ticker.Draw(canvas, bounds, opacity, content);
		}
		_painters.FocusTimer.DrawCompletionConfetti(canvas, opacity);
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
				DrawCoverWidget(canvas, bounds, opacity);
				break;
			case WidgetTiles.MusicRecord:
				DrawRecordWidget(canvas, bounds, opacity);
				break;
			case WidgetTiles.Proxy:
				_painters.Proxy.DrawWidget(canvas, bounds, opacity, content.Proxy,
					content.ProxyListOpen, content.ProxyScroll, pointer, this);
				break;
			default:
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Pick widgets in Settings > Widgets"), _captionFont, bounds.Width - 24f), bounds.MidX, bounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
				break;
		}
	}

	private void DrawWidgetCornerLabel(SKCanvas canvas, string label, float right, SKRect bounds, float opacity)
	{
		_textPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label.ToUpper(CultureInfo.CurrentCulture), right, bounds.Top + 19f, SKTextAlign.Right, _captionFont, _textPaint);
	}

	private void DrawWidgetEmptyState(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, string message, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY - 8f, 18f, GetMutedTextColor(153, opacity));
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(message, _captionFont, bounds.Width - 20f), bounds.MidX, bounds.MidY + 16f, SKTextAlign.Center, _captionFont, _textPaint);
	}
}
