using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private readonly record struct CurrencyRow(RateLine Line, string PairLabel, string RateText, string? ChangeText);

	private struct CurrencySparklineCache
	{
		public IReadOnlyList<double>? Source;
		public SKRect Bounds;
		public SKPath? Path;
		public SKPoint LastPoint;
	}

	private SKPathBuilder? _currencySparklineBuilder;
	private RatesSnapshot? _currencySource;
	private CultureInfo? _currencyCulture;
	private SKFont? _currencyCaptionFont;
	private SKFont? _currencyMonoFont;
	private readonly CurrencyRow[] _currencyRows = new CurrencyRow[3];
	private int _currencyRowCount;
	private float _currencyBaseSampleWidth;
	private float _currencyMaxRateWidth;
	private float _currencyChangeWidth;
	private readonly CurrencySparklineCache[] _currencySparklines = new CurrencySparklineCache[3];

	private void DrawCurrencyWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		RatesSnapshot rates = extras.Rates ?? RatesSnapshot.Empty;
		if (rates.Lines.Count == 0)
		{
			string message = rates.Note switch
			{
				"loading" => GlimbarLocalization.Translate("Looking up rates…"),
				"offline" => GlimbarLocalization.Translate("No connection right now"),
				"unknown" => GlimbarLocalization.Translate("No rates for those currencies"),
				_ => GlimbarLocalization.Translate("Add currencies in Settings"),
			};
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Banknote, message, opacity);
			return;
		}
		CultureInfo culture = CultureInfo.CurrentCulture;
		EnsureCurrencyRows(rates, culture);
		float pairLeft = bounds.Left + 12f;
		float changeRight = bounds.Right - 12f;
		int rowCount = Math.Min(3, rates.Lines.Count);
		float rowSpacing = MathF.Min(20f, (bounds.Height - 22f) / (float)Math.Max(1, rowCount - 1));
		float firstRowY = ((rowCount == 1) ? bounds.MidY : (bounds.MidY - rowSpacing * (float)(rowCount - 1) / 2f));
		float rateRight = changeRight - _currencyChangeWidth - 8f;
		float chartLeft = pairLeft + _currencyBaseSampleWidth + 8f;
		float chartRight = rateRight - _currencyMaxRateWidth - 8f;
		for (int index = 0; index < rowCount; index++)
		{
			RateLine quote = rates.Lines[index];
			CurrencyRow row = _currencyRows[index];
			float rowY = firstRowY + (float)index * rowSpacing;
			float baseline = rowY + 4f;
			_textPaint.Color = GetMutedTextColor(176, opacity);
			DrawText(canvas, row.PairLabel, pairLeft, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			if (row.ChangeText is not null)
			{
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, row.ChangeText, changeRight, baseline, SKTextAlign.Right, _captionFont, _textPaint);
			}
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, row.RateText, rateRight, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			if (chartRight - chartLeft > 20f)
			{
				DrawExchangeRateSparkline(canvas, index, new SKRect(chartLeft, rowY - 4f, chartRight, rowY + 4f), quote.Week, opacity);
			}
		}
	}

	private void EnsureCurrencyRows(RatesSnapshot rates, CultureInfo culture)
	{
		int rowCount = Math.Min(3, rates.Lines.Count);
		bool matches = ReferenceEquals(_currencySource, rates) && ReferenceEquals(_currencyCulture, culture) &&
			ReferenceEquals(_currencyCaptionFont, _captionFont) && ReferenceEquals(_currencyMonoFont, _monoCaptionFont) &&
			_currencyRowCount == rowCount;
		if (matches)
		{
			for (int index = 0; index < rowCount; index++)
			{
				if (!ReferenceEquals(_currencyRows[index].Line, rates.Lines[index]))
				{
					matches = false;
					break;
				}
			}
		}
		if (matches)
		{
			return;
		}
		_currencySource = rates;
		_currencyCulture = culture;
		_currencyCaptionFont = _captionFont;
		_currencyMonoFont = _monoCaptionFont;
		_currencyRowCount = rowCount;
		float maxRateWidth = 0f;
		for (int index = 0; index < rowCount; index++)
		{
			RateLine line = rates.Lines[index];
			string rateText = line.Rate >= 100.0
				? line.Rate.ToString("#,0.00", culture)
				: line.Rate.ToString("0.####", culture);
			string? changeText = line.ChangePercent is double changePercent
				? ((changePercent >= 0.0 ? "+" : "") + changePercent.ToString("0.00", culture) + "%")
				: null;
			_currencyRows[index] = new CurrencyRow(line, rates.Base + "→" + line.Code, rateText, changeText);
			maxRateWidth = MathF.Max(maxRateWidth, MeasureTextWidth(_monoCaptionFont, rateText));
		}
		_currencyBaseSampleWidth = MeasureTextWidth(_captionFont, rates.Base + "→XXX");
		_currencyMaxRateWidth = maxRateWidth;
		_currencyChangeWidth = MeasureTextWidth(_captionFont, "+0.00%");
	}

	private void DrawExchangeRateSparkline(SKCanvas canvas, int index, SKRect bounds, IReadOnlyList<double> rates, float opacity)
	{
		ref CurrencySparklineCache cache = ref _currencySparklines[index];
		if (rates.Count < 2)
		{
			cache.Path?.Dispose();
			cache.Path = null;
			cache.Source = null;
			return;
		}
		if (cache.Path is null || !ReferenceEquals(cache.Source, rates) || cache.Bounds != bounds)
		{
			double minimum = rates[0];
			double maximum = minimum;
			for (int rateIndex = 1; rateIndex < rates.Count; rateIndex++)
			{
				double rate = rates[rateIndex];
				if (rate < minimum) minimum = rate;
				if (rate > maximum) maximum = rate;
			}
			double range = maximum - minimum;
			var builder = _currencySparklineBuilder ??= new SKPathBuilder();
			builder.Reset();
			for (int rateIndex = 0; rateIndex < rates.Count; rateIndex++)
			{
				float x = bounds.Left + bounds.Width * (float)rateIndex / (float)(rates.Count - 1);
				float y = range <= 0.0 ? bounds.MidY : bounds.Bottom - (float)((rates[rateIndex] - minimum) / range) * bounds.Height;
				if (rateIndex == 0)
				{
					builder.MoveTo(x, y);
				}
				else
				{
					builder.LineTo(x, y);
				}
			}
			cache.Path?.Dispose();
			cache.Path = builder.Detach();
			cache.Source = rates;
			cache.Bounds = bounds;
			cache.LastPoint = cache.Path.LastPoint;
		}
		_hairlineStrokePaint.StrokeWidth = 1.2f;
		_hairlineStrokePaint.Color = GetMutedTextColor(153, opacity);
		canvas.DrawPath(cache.Path, _hairlineStrokePaint);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(cache.LastPoint, 1.6f, _fillPaint);
	}

	private void DisposeCurrencySparklines()
	{
		for (int index = 0; index < _currencySparklines.Length; index++)
		{
			ref CurrencySparklineCache cache = ref _currencySparklines[index];
			cache.Path?.Dispose();
			cache.Path = null;
			cache.Source = null;
		}
	}
}
