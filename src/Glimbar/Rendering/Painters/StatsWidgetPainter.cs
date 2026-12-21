using System;
using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class StatsWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private static readonly string[] StatsLabels = ["CPU", "GPU", "RAM"];
	private readonly float[][] _history = new float[3][]
	{
		new float[40],
		new float[40],
		new float[40]
	};
	private int _sampleCount;
	private double _lastSampleAt = double.NegativeInfinity;
	private Sparkline[]? _sparklines;
	private StatsSnapshot _statsTextSnapshot;
	private bool _statsTextValid;
	private bool _statsTextFahrenheit;
	private bool _statsTextBits;
	private CultureInfo? _statsCulture;
	private string? _statsLanguage;
	private readonly string[] _statsUsageTexts = new string[3];
	private readonly string?[] _statsTemperatureTexts = new string?[3];
	private string _statsDownloadText = "";
	private string _statsUploadText = "";
	private string _statsDiskText = "";
	private string _statsVramText = "";
	private string _statsGpuPerfText = "";
	private string _statsTopProcessText = "";

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		StatsSnapshot stats = content.Stats;
		EnsureTexts(stats);
		ReadOnlySpan<float?> usageValues = [
			stats.CpuAvailable ? stats.Cpu : null,
			stats.GpuAvailable ? stats.Gpu : null,
			stats.MemoryAvailable ? stats.Memory : null
		];
		ReadOnlySpan<float?> temperatures = [stats.CpuTemp, stats.GpuTemp, null];
		ReadOnlySpan<SKColor> seriesColors = [GetAccentColor(), _seriesPurple, _pinOrange];
		UpdateHistory(usageValues);
		bool showTemperatures = stats.CpuTemp.HasValue || stats.GpuTemp.HasValue;
		bool showSecondary = stats.Unavailable != global::Glimbar.Core.Diagnostics.StatsUnavailable.None ||
			stats.GpuMemoryUsedGb.HasValue || stats.DiskReadBytesPerSec.HasValue ||
			stats.GpuPowerPercent.HasValue || stats.GpuFanRpm.HasValue || stats.TopProcess.HasValue;
		float labelLeft = bounds.Left + 12f;
		float chartLeft = labelLeft + 30f;
		float chartRight = bounds.Right - (showTemperatures ? 74f : 46f);
		int rowCount = showSecondary ? 6 : 4;
		float rowHeight = MathF.Min(15f, (bounds.Height - (showSecondary ? 8f : 12f)) / rowCount);
		float firstRowY = bounds.Top + (bounds.Height - rowHeight * rowCount) / 2f + rowHeight * 0.6f;
		for (int seriesIndex = 0; seriesIndex < 3; seriesIndex++)
		{
			float rowY = firstRowY + (float)seriesIndex * rowHeight;
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, StatsLabels[seriesIndex], labelLeft, rowY + 3.5f, SKTextAlign.Left, _captionFont, _textPaint);
			float? usage = usageValues[seriesIndex];
			bool highUsage = usage.HasValue && usage.GetValueOrDefault() > 90f;
			SKColor seriesColor = (highUsage ? _removeRed : seriesColors[seriesIndex]);
			float usageRight = (showTemperatures ? (bounds.Right - 40f) : (bounds.Right - 12f));
			if (!usage.HasValue)
			{
				float placeholderRight = MathF.Max(chartLeft, MathF.Min(chartRight, usageRight - MeasureTextWidth(_captionFont, GlimbarLocalization.Translate("n/a")) - 6f));
				_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
				canvas.DrawRect(new SKRect(chartLeft, rowY - 0.5f, placeholderRight, rowY + 0.5f), _fillPaint);
			}
			else
			{
				DrawSparkline(canvas, seriesIndex, new SKRect(chartLeft, rowY - 6f, chartRight, rowY + 5f), seriesColor, opacity);
			}
			_textPaint.Color = (highUsage ? _removeRed : GetForegroundColor()).WithAlpha((byte)(230f * opacity));
			string usageText = _statsUsageTexts[seriesIndex];
			DrawText(canvas, usageText, usageRight, rowY + 3.5f, SKTextAlign.Right, (!usage.HasValue) ? _captionFont : _monoCaptionFont, _textPaint);
			if (_statsTemperatureTexts[seriesIndex] is { } temperatureText && temperatures[seriesIndex] is float celsius)
			{
				int heatBand = global::Glimbar.Core.Widgets.Data.WeatherValueConverter.GetHeatBand(celsius);
				_textPaint.Color = (heatBand switch
				{
					1 => _pinOrange,
					2 => _removeRed,
					_ => GetMutedTextColor(176, 1f),
				}).WithAlpha((byte)(230f * opacity));
				DrawText(canvas, temperatureText, bounds.Right - 12f, rowY + 3.5f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			}
		}
		_textPaint.Color = GetMutedTextColor(153, opacity);
		if (showSecondary)
		{
			DrawNetworkAndDiskRates(canvas, labelLeft, bounds.Right - 12f, firstRowY + 3f * rowHeight + 1f);
			DrawVramAndGpuPerformance(canvas, labelLeft, bounds.Right - 12f, firstRowY + 4f * rowHeight + 1f);
			DrawTopProcess(canvas, labelLeft, bounds.Right - 12f, firstRowY + 5f * rowHeight + 1f);
		}
		else
		{
			DrawLegacyNetworkRates(canvas, labelLeft, bounds.Right - 12f, firstRowY + 3f * rowHeight + 4f);
		}
	}

	private void EnsureTexts(StatsSnapshot stats)
	{
		CultureInfo culture = CultureInfo.CurrentCulture;
		string language = GlimbarLocalization.CurrentLanguage.Code;
		if (_statsTextValid && _statsTextSnapshot.Equals(stats) && _statsTextFahrenheit == StatsFahrenheit &&
			_statsTextBits == NetworkInBits && ReferenceEquals(_statsCulture, culture) && _statsLanguage == language)
		{
			return;
		}
		_statsTextValid = true;
		_statsTextSnapshot = stats;
		_statsTextFahrenheit = StatsFahrenheit;
		_statsTextBits = NetworkInBits;
		_statsCulture = culture;
		_statsLanguage = language;
		ReadOnlySpan<float?> usage = [
			stats.CpuAvailable ? stats.Cpu : null,
			stats.GpuAvailable ? stats.Gpu : null,
			stats.MemoryAvailable ? stats.Memory : null
		];
		ReadOnlySpan<float?> temperatures = [stats.CpuTemp, stats.GpuTemp, null];
		for (int index = 0; index < 3; index++)
		{
			_statsUsageTexts[index] = usage[index] is float percent ? $"{percent:0}%" : GlimbarLocalization.Translate("n/a");
			_statsTemperatureTexts[index] = temperatures[index] is float celsius
				? global::Glimbar.Core.Widgets.Data.WeatherValueConverter.FormatTemperature(celsius, StatsFahrenheit)
				: null;
		}
		_statsDownloadText = "↓ " + TransferRateFormatter.FormatRate(stats.DownBytesPerSec, NetworkInBits);
		_statsUploadText = "↑ " + TransferRateFormatter.FormatRate(stats.UpBytesPerSec, NetworkInBits);
		_statsDiskText = stats.DiskAvailable && stats.DiskReadBytesPerSec is double diskRead && stats.DiskWriteBytesPerSec is double diskWrite
			? $"DISK ↓ {TransferRateFormatter.FormatRate(diskRead, NetworkInBits)} ↑ {TransferRateFormatter.FormatRate(diskWrite, NetworkInBits)}"
			: "DISK n/a";
		_statsVramText = stats.GpuMemoryAvailable && stats.GpuMemoryUsedGb is double vramUsed
			? stats.GpuMemoryTotalGb is double vramTotal
				? $"VRAM {vramUsed:0.0}/{vramTotal:0.0}G"
				: $"VRAM {vramUsed:0.0}G"
			: "VRAM n/a";
		string powerText = stats.GpuPerformanceAvailable && stats.GpuPowerPercent is float power ? $"P {power:0}%" : "";
		string fanText = stats.GpuPerformanceAvailable && stats.GpuFanRpm is int fan ? $"F {fan}rpm" : "";
		_statsGpuPerfText = powerText.Length > 0 || fanText.Length > 0
			? (powerText.Length > 0 && fanText.Length > 0 ? powerText + " · " + fanText : powerText + fanText)
			: "GPU perf n/a";
		_statsTopProcessText = stats.ProcessesAvailable && stats.TopProcess is { } top
			? $"TOP {top.Name} {top.CpuPercent:0}% {FormatProcessMemory(top.WorkingSetBytes)}"
			: "TOP n/a";
	}

	private void DrawNetworkAndDiskRates(SKCanvas canvas, float left, float right, float top)
	{
		string networkText = _statsDownloadText + "  " + _statsUploadText;
		string diskText = _statsDiskText;
		float availableWidth = right - left;
		float combinedWidth = MeasureTextWidth(_monoCaptionFont, networkText) + 10f + MeasureTextWidth(_monoCaptionFont, diskText);
		float scale = ((combinedWidth > availableWidth && combinedWidth > 0f) ? (availableWidth / combinedWidth) : 1f);
		canvas.Save();
		canvas.Translate(left, top);
		canvas.Scale(scale);
		DrawText(canvas, networkText, 0f, 0f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		DrawText(canvas, diskText, availableWidth / scale, 0f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		canvas.Restore();
	}

	private void DrawLegacyNetworkRates(SKCanvas canvas, float left, float right, float top)
	{
		string downloadText = _statsDownloadText;
		string uploadText = _statsUploadText;
		float availableWidth = right - left;
		float combinedWidth = MeasureTextWidth(_monoCaptionFont, downloadText) + 10f + MeasureTextWidth(_monoCaptionFont, uploadText);
		float scale = ((combinedWidth > availableWidth && combinedWidth > 0f) ? (availableWidth / combinedWidth) : 1f);
		canvas.Save();
		canvas.Translate(left, top);
		canvas.Scale(scale);
		DrawText(canvas, downloadText, 0f, 0f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		DrawText(canvas, uploadText, availableWidth / scale, 0f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		canvas.Restore();
	}

	private void DrawVramAndGpuPerformance(SKCanvas canvas, float left, float right, float top)
	{
		float vramWidth = MeasureTextWidth(_monoCaptionFont, _statsVramText);
		DrawText(canvas, _statsVramText, left, top, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		float perfLeft = left + vramWidth + 10f;
		float perfWidth = right - perfLeft;
		if (perfWidth < 48f)
			return;
		string perfText = EllipsizeText(_statsGpuPerfText, _monoCaptionFont, perfWidth);
		DrawText(canvas, perfText, right, top, SKTextAlign.Right, _monoCaptionFont, _textPaint);
	}

	private void DrawTopProcess(SKCanvas canvas, float left, float right, float top)
	{
		string processText = EllipsizeText(_statsTopProcessText, _monoCaptionFont, MathF.Max(0f, right - left));
		DrawText(canvas, processText, left, top, SKTextAlign.Left, _monoCaptionFont, _textPaint);
	}

	private static string FormatProcessMemory(long bytes)
	{
		if (bytes <= 0)
			return "";
		if (bytes >= 1024L * 1024 * 1024)
			return $"{bytes / (1024.0 * 1024 * 1024):0.0}G";
		return $"{bytes / (1024.0 * 1024):0}M";
	}

	private void UpdateHistory(ReadOnlySpan<float?> values)
	{
		if (_animationClock - _lastSampleAt < 1.0)
		{
			return;
		}
		_lastSampleAt = _animationClock;
		if (_sampleCount == 0)
		{
			for (int seriesIndex = 0; seriesIndex < 3; seriesIndex++)
			{
				Array.Fill(_history[seriesIndex], values[seriesIndex].GetValueOrDefault());
			}
			_sampleCount = 40;
			return;
		}
		for (int seriesIndex = 0; seriesIndex < 3; seriesIndex++)
		{
			float[] history = _history[seriesIndex];
			Array.Copy(history, 1, history, 0, 39);
			history[39] = values[seriesIndex].GetValueOrDefault();
		}
		_sampleCount = Math.Min(40, _sampleCount + 1);
	}

	private sealed class Sparkline : IDisposable
	{
		public SKPath? Trend;
		public SKPath? Area;
		public SKShader? Fill;
		public float LatestY;
		private (double Sample, SKRect Bounds) _geometry;
		private (float Top, float Bottom, SKColor Start) _gradient;

		public void Update(double sample, float[] history, SKRect bounds, SKColor start)
		{
			if (Trend == null || _geometry != (sample, bounds))
			{
				float spacing = bounds.Width / (history.Length - 1);
				using var builder = new SKPathBuilder();
				for (int i = 0; i < history.Length; i++)
				{
					float x = bounds.Left + i * spacing;
					LatestY = bounds.Bottom - Math.Clamp(history[i], 0f, 100f) / 100f * bounds.Height;
					if (i == 0) builder.MoveTo(x, LatestY);
					else builder.LineTo(x, LatestY);
				}
				Trend?.Dispose();
				Trend = builder.Snapshot();
				builder.LineTo(bounds.Right, bounds.Bottom);
				builder.LineTo(bounds.Left, bounds.Bottom);
				builder.Close();
				Area?.Dispose();
				Area = builder.Detach();
				_geometry = (sample, bounds);
			}
			if (Fill == null || _gradient != (bounds.Top, bounds.Bottom, start))
			{
				Fill?.Dispose();
				Fill = SKShader.CreateLinearGradient(new SKPoint(0f, bounds.Top), new SKPoint(0f, bounds.Bottom),
					[start, start.WithAlpha(0)], SKShaderTileMode.Clamp);
				_gradient = (bounds.Top, bounds.Bottom, start);
			}
		}

		public void Dispose()
		{
			Trend?.Dispose();
			Area?.Dispose();
			Fill?.Dispose();
		}
	}

	private void DrawSparkline(SKCanvas canvas, int series, SKRect bounds, SKColor color, float opacity)
	{
		_sparklines ??= [new(), new(), new()];
		var chart = _sparklines[series];
		chart.Update(_lastSampleAt, _history[series], bounds, color.WithAlpha((byte)(96f * opacity)));
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = chart.Fill;
		canvas.DrawPath(chart.Area, _fillPaint);
		_fillPaint.Shader = null;
		_hairlineStrokePaint.StrokeWidth = 1.4f;
		_hairlineStrokePaint.Color = color.WithAlpha((byte)(255f * opacity));
		canvas.DrawPath(chart.Trend, _hairlineStrokePaint);
		_fillPaint.Color = color.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(bounds.Right, chart.LatestY, 1.8f, _fillPaint);
	}

	internal override void DisposeResources()
	{
		if (_sparklines != null)
		{
			foreach (var chart in _sparklines)
				chart.Dispose();
			_sparklines = null;
		}
	}
}
