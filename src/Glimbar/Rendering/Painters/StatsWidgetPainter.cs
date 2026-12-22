using System;
using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class StatsWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private static readonly string[] StatsLabels = ["CPU", "GPU", "RAM"];
	private Sparkline[]? _sparklines;
	private const string Missing = "—";
	private (StatsSnapshot Stats, bool Fahrenheit, bool Bits, CultureInfo Culture)? _textKey;
	private readonly string[] _usage = new string[3];
	private readonly string?[] _temperatures = new string?[2];
	private (string Label, string Value)[]? _details;
	private string _processUsage = "";

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, bool details = false)
	{
		StatsSnapshot stats = content.Stats;
		bool sampled = stats != StatsSnapshot.Empty;
		ReadOnlySpan<float?> usage = [
			sampled && stats.CpuAvailable ? stats.Cpu : null,
			stats.GpuAvailable ? stats.Gpu : null,
			sampled && stats.MemoryAvailable ? stats.Memory : null
		];
		ReadOnlySpan<float?> temperatures = [
			(stats.Unavailable & StatsUnavailable.CpuTemperature) == 0 ? stats.CpuTemp : null,
			(stats.Unavailable & StatsUnavailable.GpuTemperature) == 0 ? stats.GpuTemp : null
		];
		_sparklines ??= [new(), new(), new()];
		for (int i = 0; i < usage.Length; i++)
			if (usage[i] is float value) _sparklines[i].Sample(_animationClock, value);
		var key = (stats, StatsFahrenheit, NetworkInBits, CultureInfo.CurrentCulture);
		if (_textKey is not { } cached || cached != key)
		{
			_textKey = key;
			_details = null;
			for (int i = 0; i < usage.Length; i++)
				_usage[i] = usage[i] is float percent ? $"{percent:0}%" : Missing;
			for (int i = 0; i < temperatures.Length; i++)
				_temperatures[i] = temperatures[i] is float celsius ? WeatherValueConverter.FormatTemperature(celsius, StatsFahrenheit) : null;
		}
		if (details)
		{
			DrawDetails(canvas, bounds, opacity, stats);
			return;
		}

		ReadOnlySpan<SKColor> colors = [GetAccentColor(), _seriesPurple, _pinOrange];
		float right = bounds.Right - 14f;
		float temperatureWidth = 0f;
		if (_temperatures[0] != null || _temperatures[1] != null)
			temperatureWidth = StatsFahrenheit || _temperatures[0]?.Length > 3 || _temperatures[1]?.Length > 3 ? 34f : 28f;
		float usageRight = right - temperatureWidth;
		float chartLeft = bounds.Left + 43f;
		float chartRight = usageRight - 33f;
		for (int i = 0; i < usage.Length; i++)
		{
			float y = bounds.MidY + (i - 1) * 20f;
			_textPaint.Color = GetMutedTextColor(175, opacity);
			DrawText(canvas, StatsLabels[i], bounds.Left + 12f, y + 3.5f, SKTextAlign.Left, _captionFont, _textPaint);
			bool high = usage[i] > 90f;
			if (usage[i].HasValue)
				DrawSparkline(canvas, _sparklines[i], new SKRect(chartLeft, y - 6f, chartRight, y + 5f), high ? _removeRed : colors[i], opacity);
			else
			{
				_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
				canvas.DrawRect(new SKRect(chartLeft, y - 0.5f, chartRight, y + 0.5f), _fillPaint);
			}
			_textPaint.Color = (high ? _removeRed : GetForegroundColor()).WithAlpha((byte)(247f * opacity));
			DrawText(canvas, _usage[i], usageRight, y + 3.5f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			if (i < temperatures.Length && temperatures[i] is float temperature && _temperatures[i] is { } text)
			{
				_textPaint.Color = WeatherValueConverter.GetHeatBand(temperature) switch
				{
					1 => _pinOrange.WithAlpha((byte)(230f * opacity)),
					2 => _removeRed.WithAlpha((byte)(230f * opacity)),
					_ => GetMutedTextColor(156, opacity)
				};
				DrawText(canvas, text, right, y + 3.5f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			}
		}
	}

	private void DrawDetails(SKCanvas canvas, SKRect bounds, float opacity, StatsSnapshot stats)
	{
		if (_details == null)
		{
			bool network = stats != StatsSnapshot.Empty && stats.NetworkAvailable;
			_details = [
				("Download", network ? TransferRateFormatter.FormatRate(stats.DownBytesPerSec, NetworkInBits) : Missing),
				("Upload", network ? TransferRateFormatter.FormatRate(stats.UpBytesPerSec, NetworkInBits) : Missing),
				("Disk read", stats.DiskAvailable && stats.DiskReadBytesPerSec is double read ? TransferRateFormatter.FormatRate(read, false) : Missing),
				("Disk write", stats.DiskAvailable && stats.DiskWriteBytesPerSec is double write ? TransferRateFormatter.FormatRate(write, false) : Missing),
				("Memory", stats.MemoryAvailable && stats.TotalGb > 0 ? FormatMemory(stats.UsedGb, stats.TotalGb) : Missing),
				("VRAM", stats.GpuMemoryAvailable && stats.GpuMemoryUsedGb is double used ? FormatMemory(used, stats.GpuMemoryTotalGb) : Missing),
				("GPU power", stats.GpuPerformanceAvailable && stats.GpuPowerPercent is float power ? $"{power:0}%" : Missing),
				("GPU fan", stats.GpuPerformanceAvailable && stats.GpuFanRpm is int rpm ? $"{rpm} rpm" : Missing)
			];
			_processUsage = stats.ProcessesAvailable && stats.TopProcess is { } top
				? $"{top.CpuPercent:0}%  ·  {FormatProcessMemory(top.WorkingSetBytes)}" : Missing;
		}

		float headerY = bounds.Top + 12f;
		SKPoint? pointer = GetPanelPointer();
		Context.DrawIconButton(canvas, bounds.Left, headerY, GlimbarIcon.ChevronLeft, IslandHit.StatsBack, opacity, pointer);
		Context.DrawIconButton(canvas, bounds.Right - 24f, headerY, GlimbarIcon.Settings, IslandHit.WidgetSettings, opacity, pointer);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(245f * opacity));
		DrawText(canvas, GlimbarLocalization.Translate("Hardware monitoring"), bounds.Left + 28f, headerY + 4.5f, SKTextAlign.Left, _bodyFont, _textPaint);

		float left = bounds.Left + 8f, right = bounds.Right - 8f;
		float width = (right - left - 32f) / 2f;
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(30f * opacity));
		canvas.DrawRect(bounds.MidX - 0.5f, bounds.Top + 33f, 1f, 80f, _fillPaint);
		canvas.DrawRect(left, bounds.Bottom - 29f, right - left, 1f, _fillPaint);
		for (int i = 0; i < _details.Length; i++)
		{
			var (label, value) = _details[i];
			float x = i % 2 == 0 ? left : bounds.MidX + 16f;
			float y = bounds.Top + 44f + i / 2 * 22f;
			_textPaint.Color = GetMutedTextColor(166, opacity);
			DrawText(canvas, GlimbarLocalization.Translate(label), x, y, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(235f * opacity));
			DrawText(canvas, value, x + width, y, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		}

		string processLabel = GlimbarLocalization.Translate("Highest CPU");
		float baseline = bounds.Bottom - 8f;
		_textPaint.Color = GetMutedTextColor(166, opacity);
		DrawText(canvas, processLabel, left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(235f * opacity));
		DrawText(canvas, _processUsage, right, baseline, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		if (stats.ProcessesAvailable && stats.TopProcess is { } process)
		{
			float nameLeft = left + MeasureTextWidth(_captionFont, processLabel) + 12f;
			float available = right - nameLeft - MeasureTextWidth(_monoCaptionFont, _processUsage) - 12f;
			DrawText(canvas, EllipsizeText(process.Name, _captionFont, available), nameLeft, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private static string FormatMemory(double used, double? total) => total > 0 ? $"{used:0.0}/{total:0.#} GB" : $"{used:0.0} GB";

	private static string FormatProcessMemory(long bytes) => bytes >= 1024L * 1024 * 1024
		? $"{bytes / (1024.0 * 1024 * 1024):0.0} GB" : $"{bytes / (1024.0 * 1024):0} MB";

	private sealed class Sparkline : IDisposable
	{
		private readonly float[] _history = new float[40];
		private double _lastSampleAt = double.NegativeInfinity;
		public SKPath? Trend;
		public SKPath? Area;
		public SKShader? Fill;
		public float LatestY;
		private (double Sample, SKRect Bounds) _geometry;
		private (float Top, float Bottom, SKColor Start) _gradient;

		public void Sample(double now, float value)
		{
			if (now - _lastSampleAt < 1.0) return;
			if (double.IsNegativeInfinity(_lastSampleAt))
				Array.Fill(_history, value);
			else
			{
				Array.Copy(_history, 1, _history, 0, _history.Length - 1);
				_history[^1] = value;
			}
			_lastSampleAt = now;
		}

		public void Update(SKRect bounds, SKColor start)
		{
			if (Trend == null || _geometry != (_lastSampleAt, bounds))
			{
				float spacing = bounds.Width / (_history.Length - 1);
				using var builder = new SKPathBuilder();
				for (int i = 0; i < _history.Length; i++)
				{
					float x = bounds.Left + i * spacing;
					LatestY = bounds.Bottom - Math.Clamp(_history[i], 0f, 100f) / 100f * bounds.Height;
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
				_geometry = (_lastSampleAt, bounds);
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

	private void DrawSparkline(SKCanvas canvas, Sparkline chart, SKRect bounds, SKColor color, float opacity)
	{
		chart.Update(bounds, color.WithAlpha((byte)(96f * opacity)));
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
