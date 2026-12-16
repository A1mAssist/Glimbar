using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Widgets.Data;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPaint? _tickerFadePaint;
	private SKShader? _tickerFadeShader;
	private SKRect _tickerFadeKey;

	private void DrawTickerStrip(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		float baseline = bounds.Bottom - 12f - _metrics.TickerStripHeight / 2f + 4f;
		float left = bounds.Left + 16f;
		float right = bounds.Right - 16f;
		if (content.Ticker.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, (content.TickerStatus.Length > 0) ? content.TickerStatus : GlimbarLocalization.Translate("Loading prices"), (left + right) / 2f, baseline, SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}
		var measuredQuotes = new List<(Quote Quote, string PriceText, string ChangeText, float Width)>();
		float totalWidth = 0f;
		foreach (Quote quote in content.Ticker)
		{
			string priceText = global::Glimbar.Core.Widgets.Data.CryptoQuoteSource.FormatPrice(quote.Price);
			string changeText = ((quote.ChangePercent >= 0.0) ? "▲ " : "▼ ") + Math.Abs(quote.ChangePercent).ToString("0.0", CultureInfo.InvariantCulture) + "%";
			float quoteWidth = MeasureTextWidth(_captionFont, quote.Symbol) + 5f + MeasureTextWidth(_monoCaptionFont, priceText) + 5f + MeasureTextWidth(_monoCaptionFont, changeText);
			measuredQuotes.Add((quote, priceText, changeText, quoteWidth));
			totalWidth += quoteWidth + 18f;
		}
		totalWidth -= 18f;
		float availableWidth = right - left;
		if (totalWidth <= availableWidth || ReduceMotion)
		{
			float quoteX = (left + right) / 2f - MathF.Min(totalWidth, availableWidth) / 2f;
			foreach (var entry in measuredQuotes)
			{
				if (quoteX + entry.Width > right + 0.5f)
				{
					break;
				}
				quoteX = DrawTickerQuote(canvas, entry.Quote, entry.PriceText, entry.ChangeText, quoteX, baseline, opacity) + 18f;
			}
			return;
		}
		float loopWidth = totalWidth + 36f;
		_tickerOffset = (_tickerOffset + _frameDeltaSeconds * 24f) % loopWidth;
		RequestAnimationFrameIfMotionEnabled("DrawTickerStrip");
		SKRect clipBounds = new SKRect(left, baseline - 14f, right, baseline + 6f);
		canvas.Save();
		canvas.ClipRect(clipBounds);
		canvas.SaveLayer(clipBounds, null);
		for (int copyIndex = 0; copyIndex < 2; copyIndex++)
		{
			float quoteX = left - _tickerOffset + (float)copyIndex * loopWidth;
			foreach (var entry in measuredQuotes)
			{
				if (quoteX > right)
				{
					break;
				}
				if (quoteX + entry.Width >= left)
				{
					DrawTickerQuote(canvas, entry.Quote, entry.PriceText, entry.ChangeText, quoteX, baseline, opacity);
				}
				quoteX += entry.Width + 18f;
			}
		}
		if (_tickerFadeShader is null || _tickerFadeKey != clipBounds)
		{
			_tickerFadeShader?.Dispose();
			_tickerFadeShader = SKShader.CreateLinearGradient(new SKPoint(left, 0f), new SKPoint(right, 0f), new SKColor[4]
			{
				SKColors.Transparent,
				SKColors.Black,
				SKColors.Black,
				SKColors.Transparent
			}, new float[4] { 0f, 0.08f, 0.92f, 1f }, SKShaderTileMode.Clamp);
			_tickerFadeKey = clipBounds;
		}
		_tickerFadePaint ??= new SKPaint { BlendMode = SKBlendMode.DstIn };
		_tickerFadePaint.Shader = _tickerFadeShader;
		canvas.DrawRect(clipBounds, _tickerFadePaint);
		_tickerFadePaint.Shader = null;
		canvas.Restore();
		canvas.Restore();
	}

	private float DrawTickerQuote(SKCanvas canvas, Quote quote, string priceText, string changeText, float x, float baseline, float opacity)
	{
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, quote.Symbol, x, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		x += MeasureTextWidth(_captionFont, quote.Symbol) + 5f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, priceText, x, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		x += MeasureTextWidth(_monoCaptionFont, priceText) + 5f;
		_textPaint.Color = ((quote.ChangePercent >= 0.0) ? _tilePositiveGreen : _tileNegativeRed).WithAlpha((byte)(224f * opacity));
		DrawText(canvas, changeText, x, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		return x + MeasureTextWidth(_monoCaptionFont, changeText);
	}
}
