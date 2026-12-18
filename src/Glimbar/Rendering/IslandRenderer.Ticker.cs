using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Widgets.Data;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private struct TickerEntry
	{
		public string Symbol;
		public string PriceText;
		public string ChangeText;
		public double Price;
		public double ChangePercent;
		public bool Positive;
		public float SymbolWidth;
		public float PriceWidth;
		public float ChangeWidth;

		public readonly float Width => SymbolWidth + 5f + PriceWidth + 5f + ChangeWidth;
	}

	private SKPaint? _tickerFadePaint;
	private SKShader? _tickerFadeShader;
	private SKRect _tickerFadeKey;
	private TickerEntry[] _tickerEntries = [];
	private IReadOnlyList<Quote>? _tickerSource;
	private SKFont? _tickerCaptionFont;
	private SKFont? _tickerMonoFont;
	private float _tickerTotalWidth;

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
		float totalWidth = EnsureTickerEntries(content.Ticker);
		float availableWidth = right - left;
		if (totalWidth <= availableWidth || ReduceMotion)
		{
			float quoteX = (left + right) / 2f - MathF.Min(totalWidth, availableWidth) / 2f;
			for (int index = 0; index < _tickerEntries.Length; index++)
			{
				TickerEntry entry = _tickerEntries[index];
				if (quoteX + entry.Width > right + 0.5f)
				{
					break;
				}
				quoteX = DrawTickerQuote(canvas, entry, quoteX, baseline, opacity) + 18f;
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
			for (int index = 0; index < _tickerEntries.Length; index++)
			{
				TickerEntry entry = _tickerEntries[index];
				if (quoteX > right)
				{
					break;
				}
				if (quoteX + entry.Width >= left)
				{
					DrawTickerQuote(canvas, entry, quoteX, baseline, opacity);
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

	private float EnsureTickerEntries(IReadOnlyList<Quote> quotes)
	{
		bool matches = ReferenceEquals(_tickerSource, quotes) &&
			ReferenceEquals(_tickerCaptionFont, _captionFont) &&
			ReferenceEquals(_tickerMonoFont, _monoCaptionFont) &&
			_tickerEntries.Length == quotes.Count;
		if (matches)
		{
			for (int index = 0; index < quotes.Count; index++)
			{
				Quote quote = quotes[index];
				ref readonly TickerEntry entry = ref _tickerEntries[index];
				if (!ReferenceEquals(entry.Symbol, quote.Symbol) || entry.Price != quote.Price || entry.ChangePercent != quote.ChangePercent)
				{
					matches = false;
					break;
				}
			}
		}
		if (matches)
		{
			return _tickerTotalWidth;
		}
		if (_tickerEntries.Length != quotes.Count)
		{
			_tickerEntries = new TickerEntry[quotes.Count];
		}
		float totalWidth = 0f;
		for (int index = 0; index < quotes.Count; index++)
		{
			Quote quote = quotes[index];
			string priceText = CryptoQuoteSource.FormatPrice(quote.Price);
			string changeText = ((quote.ChangePercent >= 0.0) ? "▲ " : "▼ ") + Math.Abs(quote.ChangePercent).ToString("0.0", CultureInfo.InvariantCulture) + "%";
			float symbolWidth = MeasureTextWidth(_captionFont, quote.Symbol);
			float priceWidth = MeasureTextWidth(_monoCaptionFont, priceText);
			float changeWidth = MeasureTextWidth(_monoCaptionFont, changeText);
			_tickerEntries[index] = new TickerEntry
			{
				Symbol = quote.Symbol,
				PriceText = priceText,
				ChangeText = changeText,
				Price = quote.Price,
				ChangePercent = quote.ChangePercent,
				Positive = quote.ChangePercent >= 0.0,
				SymbolWidth = symbolWidth,
				PriceWidth = priceWidth,
				ChangeWidth = changeWidth
			};
			totalWidth += symbolWidth + 5f + priceWidth + 5f + changeWidth + 18f;
		}
		_tickerSource = quotes;
		_tickerCaptionFont = _captionFont;
		_tickerMonoFont = _monoCaptionFont;
		_tickerTotalWidth = totalWidth - 18f;
		return _tickerTotalWidth;
	}

	private float DrawTickerQuote(SKCanvas canvas, in TickerEntry entry, float x, float baseline, float opacity)
	{
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, entry.Symbol, x, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		x += entry.SymbolWidth + 5f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, entry.PriceText, x, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		x += entry.PriceWidth + 5f;
		_textPaint.Color = (entry.Positive ? _tilePositiveGreen : _tileNegativeRed).WithAlpha((byte)(224f * opacity));
		DrawText(canvas, entry.ChangeText, x, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		return x + entry.ChangeWidth;
	}
}
