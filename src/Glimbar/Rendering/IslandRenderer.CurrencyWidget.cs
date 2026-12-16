using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPathBuilder? _currencySparklineBuilder;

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
		float pairLeft = bounds.Left + 12f;
		float changeRight = bounds.Right - 12f;
		int rowCount = Math.Min(3, rates.Lines.Count);
		float rowSpacing = MathF.Min(20f, (bounds.Height - 22f) / (float)Math.Max(1, rowCount - 1));
		float firstRowY = ((rowCount == 1) ? bounds.MidY : (bounds.MidY - rowSpacing * (float)(rowCount - 1) / 2f));
		float changeWidth = MeasureTextWidth(_captionFont, "+0.00%");
		string[] rateLabels = rates.Lines.Take(rowCount)
			.Select(line => line.Rate >= 100.0
				? line.Rate.ToString("#,0.00", CultureInfo.CurrentCulture)
				: line.Rate.ToString("0.####", CultureInfo.CurrentCulture)).ToArray();
		float rateRight = changeRight - changeWidth - 8f;
		float chartLeft = pairLeft + MeasureTextWidth(_captionFont, rates.Base + "→XXX") + 8f;
		float chartRight = rateRight - rateLabels.Max(label => MeasureTextWidth(_monoCaptionFont, label)) - 8f;
		for (int index = 0; index < rowCount; index++)
		{
			RateLine quote = rates.Lines[index];
			float rowY = firstRowY + (float)index * rowSpacing;
			float baseline = rowY + 4f;
			_textPaint.Color = GetMutedTextColor(176, opacity);
			DrawText(canvas, rates.Base + "→" + quote.Code, pairLeft, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			if (quote.ChangePercent is double changePercent)
			{
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, $"{((changePercent >= 0.0) ? "+" : "")}{changePercent:0.00}%", changeRight, baseline, SKTextAlign.Right, _captionFont, _textPaint);
			}
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, rateLabels[index], rateRight, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			if (chartRight - chartLeft > 20f)
			{
				DrawExchangeRateSparkline(canvas, new SKRect(chartLeft, rowY - 4f, chartRight, rowY + 4f), quote.Week, opacity);
			}
		}
	}

	private void DrawExchangeRateSparkline(SKCanvas canvas, SKRect bounds, IReadOnlyList<double> rates, float opacity)
	{
		if (rates.Count < 2)
		{
			return;
		}
		double minimum = rates.Min();
		double range = rates.Max() - minimum;
		var builder = _currencySparklineBuilder ??= new SKPathBuilder();
		builder.Reset();
		for (int index = 0; index < rates.Count; index++)
		{
			float x = bounds.Left + bounds.Width * (float)index / (float)(rates.Count - 1);
			float y = ((range <= 0.0) ? bounds.MidY : (bounds.Bottom - (float)((rates[index] - minimum) / range) * bounds.Height));
			if (index == 0)
			{
				builder.MoveTo(x, y);
			}
			else
			{
				builder.LineTo(x, y);
			}
		}
		using SKPath sparkline = builder.Detach();
		_hairlineStrokePaint.StrokeWidth = 1.2f;
		_hairlineStrokePaint.Color = GetMutedTextColor(153, opacity);
		canvas.DrawPath(sparkline, _hairlineStrokePaint);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(sparkline.LastPoint, 1.6f, _fillPaint);
	}
}
