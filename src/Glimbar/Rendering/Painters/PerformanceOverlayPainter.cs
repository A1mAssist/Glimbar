using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Formatting;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class PerformanceOverlayPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private readonly record struct OverlayLayoutKey(OverlayItem Items, bool Bars, float AvailableWidth,
		bool CpuTemperature, bool GpuTemperature, bool Fahrenheit, bool Bits, TimeFormatMode Clock);

	private sealed class OverlayLayout
	{
		public OverlayLayoutKey Key;
		public CultureInfo? Culture;
		public StripPlan Plan;
		public readonly float[] Widths = new float[OverlayStripMetrics.DisplayOrder.Length];
		public readonly (string Label, string Value, float? Level)[] Readouts = new (string, string, float?)[OverlayStripMetrics.DisplayOrder.Length];
		public StatsSnapshot? Stats;
		public float? Fps;
	}

	private static readonly DateTimeOffset MorningClockSample = new(2000, 1, 1, 11, 58, 0, TimeSpan.Zero);
	private static readonly DateTimeOffset EveningClockSample = new(2000, 1, 1, 23, 58, 0, TimeSpan.Zero);
	private readonly SKImageFilter _overlayTextShadow = SKImageFilter.CreateDropShadow(0f, 0f, 3f, 3f,
		SKColors.Black.WithAlpha(176), SKImageFilter.CreateDropShadow(0f, 0.5f, 0.9f, 0.9f, SKColors.Black.WithAlpha(byte.MaxValue)));
	private readonly SKPaint _frameGraphStrokePaint = new()
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeJoin = SKStrokeJoin.Round,
		StrokeCap = SKStrokeCap.Round
	};
	private readonly SKPathBuilder _frameGraphPath = new();
	private readonly WpfStallDetector _temperatureAvailability = new();
	private OverlayLayout? _overlayLayout;
	private StatsSnapshot _lastOverlayStats = StatsSnapshot.Empty;

	internal StripPlan OverlayStripPlan { get; private set; }
	internal float OverlayWidth { get; private set; }

	private void MeasureOverlayLayout(OverlayLayout layout, OverlayLayoutKey key, CultureInfo culture)
	{
		StripPlan plan = OverlayStripMetrics.PlanStrip(key.Items, key.Bars,
			item => MeasureOverlayItemWidth(item, true, true), key.AvailableWidth);
		float MeasureVisible(OverlayItem item) => MeasureOverlayItemWidth(item, key.CpuTemperature, key.GpuTemperature);
		plan.Width = OverlayStripMetrics.MeasureWidthCore(plan.Items, plan.Bars, MeasureVisible);
		for (int i = 0; i < layout.Widths.Length; i++)
		{
			var item = OverlayStripMetrics.DisplayOrder[i];
			if (plan.Items.HasFlag(item))
				layout.Widths[i] = MeasureVisible(item);
		}
		layout.Key = key;
		layout.Culture = culture;
		layout.Plan = plan;
		layout.Stats = null;
	}

	internal void Draw(SKCanvas canvas, SKRect bounds, float hudProgress, PanelContent content, DateTimeOffset now, float availableWidth)
	{
		float opacity = 1f - hudProgress;
		if (opacity <= 0.001f)
			return;
		StatsSnapshot statsSnapshot = content.Stats;
		if (!statsSnapshot.Equals(StatsSnapshot.Empty) && !statsSnapshot.Equals(_lastOverlayStats))
		{
			_lastOverlayStats = statsSnapshot;
			_temperatureAvailability.Record(statsSnapshot.CpuTemp.HasValue, statsSnapshot.GpuTemp.HasValue);
		}
		var key = new OverlayLayoutKey(content.OverlayItems, OverlayBars, availableWidth,
			(statsSnapshot.Unavailable & StatsUnavailable.CpuTemperature) == 0 && _temperatureAvailability.ShouldReserveCpuTemperatureWidth(),
			_temperatureAvailability.ShouldReserveGpuTemperatureWidth(),
			StatsFahrenheit, NetworkInBits, TimeFormatSetting.TimeFormatMode);
		var culture = CultureInfo.CurrentCulture;
		var layout = _overlayLayout ??= new OverlayLayout();
		if (layout.Key != key || !ReferenceEquals(layout.Culture, culture) || !culture.IsReadOnly)
			MeasureOverlayLayout(layout, key, culture);
		StripPlan plan = layout.Plan;
		float width = plan.Width;
		OverlayStripPlan = plan;
		OverlayWidth = width;
		if (!OverlayStripMetrics.HasAnyItem(plan.Items))
			return;
		float left = Side switch
		{
			IslandSide.Left => bounds.Left,
			IslandSide.Right => bounds.Right - width,
			_ => bounds.MidX - width / 2f,
		};
		float midY = bounds.MidY;
		float cursorX = left + 14f;
		canvas.Save();
		canvas.ClipRect(ClearSurface ? SKRect.Inflate(bounds, 4f, 4f) : bounds);
		if (ClearSurface)
			_textPaint.ImageFilter = _overlayTextShadow;
		bool useCache = ClearSurface && opacity >= 0.999f;
		_glyphFrameNumber++;
		byte unitAlpha = (byte)(ClearSurface ? 208 : 153);
		bool statsChanged = layout.Stats != statsSnapshot;
		for (int index = 0; index < layout.Widths.Length; index++)
		{
			OverlayItem overlayItem = OverlayStripMetrics.DisplayOrder[index];
			if ((plan.Items & overlayItem) == 0)
				continue;
			bool showBar = plan.Bars && OverlayStripMetrics.IsMetricItem(overlayItem);
			float itemRight = cursorX + layout.Widths[index] + (showBar ? 30f : 0f);
			switch (overlayItem)
			{
				case OverlayItem.Frametime:
					DrawFrameGraph(canvas, cursorX, midY, content.FrameTimes, opacity, unitAlpha, useCache);
					break;
				case OverlayItem.Clock:
					_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
					DrawOverlayText(canvas, TimeFormatSetting.FormatTime(now), itemRight, midY + 4f, SKTextAlign.Right, _monoCaptionFont, useCache);
					break;
				default:
					if (statsChanged || (overlayItem == OverlayItem.Fps && layout.Fps != content.Fps))
						layout.Readouts[index] = GetOverlayReadout(overlayItem, content, statsSnapshot);
					var (label, readout, level) = layout.Readouts[index];
					_textPaint.Color = GetMutedTextColor((int)unitAlpha, opacity);
					DrawOverlayText(canvas, label, cursorX, midY + 4f, SKTextAlign.Left, _captionFont, useCache);
					cursorX += MeasureOverlayLabelWidth(label);
					if (showBar)
					{
						DrawUsageBar(canvas, cursorX, cursorX + 30f - 4f, midY, level.GetValueOrDefault() / 100f, opacity, !level.HasValue);
						cursorX += 30f;
					}
					_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
					DrawOverlayText(canvas, readout, cursorX, midY + 4f, SKTextAlign.Left, _monoCaptionFont, useCache);
					break;
			}
			cursorX = itemRight + 12f;
		}
		layout.Stats = statsSnapshot;
		layout.Fps = content.Fps;
		_textPaint.ImageFilter = null;
		canvas.Restore();
	}

	private float MeasureOverlayItemWidth(OverlayItem item, bool showCpuTemperature, bool showGpuTemperature)
	{
		string Sample(bool temperature) => temperature ? "100% " + WeatherValueConverter.FormatTemperature(100.0, StatsFahrenheit) : "100%";
		return item switch
		{
			OverlayItem.Fps => MeasureOverlayLabelWidth("FPS") + MeasureTextWidth(_monoCaptionFont, "999"),
			OverlayItem.Frametime => MeasureFrameTimeWidth(),
			OverlayItem.Cpu => MeasureOverlayLabelWidth("CPU") + MeasureTextWidth(_monoCaptionFont, Sample(showCpuTemperature)),
			OverlayItem.Gpu => MeasureOverlayLabelWidth("GPU") + MeasureTextWidth(_monoCaptionFont, Sample(showGpuTemperature)),
			OverlayItem.Ram => MeasureOverlayLabelWidth("RAM") + MeasureTextWidth(_monoCaptionFont, "100%"),
			OverlayItem.Network => MeasureOverlayLabelWidth("↓") + MeasureTextWidth(_monoCaptionFont, TransferRateFormatter.FormatRate(104857600.0, NetworkInBits)),
			OverlayItem.Upload => MeasureOverlayLabelWidth("↑") + MeasureTextWidth(_monoCaptionFont, TransferRateFormatter.FormatRate(104857600.0, NetworkInBits)),
			OverlayItem.Clock => MathF.Max(MeasureTextWidth(_monoCaptionFont, TimeFormatSetting.FormatTime(MorningClockSample)), MeasureTextWidth(_monoCaptionFont, TimeFormatSetting.FormatTime(EveningClockSample))),
			_ => 0f,
		};
	}

	internal (string Label, string Value, float? Level) GetOverlayReadout(OverlayItem metric, PanelContent content, StatsSnapshot stats)
	{
		bool hasStats = !stats.Equals(StatsSnapshot.Empty);
		bool cpuAvailable = hasStats && stats.CpuAvailable;
		bool gpuAvailable = hasStats && stats.GpuAvailable && stats.Gpu is float;
		bool memoryAvailable = hasStats && stats.MemoryAvailable;
		bool networkAvailable = hasStats && stats.NetworkAvailable;
		return metric switch
		{
			OverlayItem.Fps => ("FPS", content.Fps?.ToString("0") ?? "–", null),
			OverlayItem.Cpu => ("CPU", cpuAvailable ? FormatUtilizationAndTemperature(stats.Cpu, stats.CpuTemp) : "–", cpuAvailable ? stats.Cpu : null),
			OverlayItem.Gpu => ("GPU", gpuAvailable ? FormatUtilizationAndTemperature(stats.Gpu.GetValueOrDefault(), stats.GpuTemp) : "–", gpuAvailable ? stats.Gpu : null),
			OverlayItem.Ram => ("RAM", memoryAvailable ? $"{stats.Memory:0}%" : "–", memoryAvailable ? stats.Memory : null),
			OverlayItem.Network => ("↓", networkAvailable ? TransferRateFormatter.FormatRate(stats.DownBytesPerSec, NetworkInBits) : "–", null),
			OverlayItem.Upload => ("↑", networkAvailable ? TransferRateFormatter.FormatRate(stats.UpBytesPerSec, NetworkInBits) : "–", null),
			_ => ("", "", null),
		};
	}

	private string FormatUtilizationAndTemperature(float utilization, float? temperature) =>
		temperature is float degrees
			? $"{utilization:0}% {WeatherValueConverter.FormatTemperature(degrees, StatsFahrenheit)}"
			: $"{utilization:0}%";

	private float MeasureOverlayLabelWidth(string label) => MeasureTextWidth(_captionFont, label) + 4f;

	private float MeasureFrameTimeWidth() =>
		62f + MeasureTextWidth(_monoCaptionFont, "99.9") + MeasureTextWidth(_captionFont, " ms");

	private static string FormatFrameTimeValue(FrameTimeGraph? graph)
	{
		if (graph is not null)
			return graph.LatestMs < 99.95f ? $"{graph.LatestMs:0.0}" : $"{Math.Min(graph.LatestMs, 9999f):0}";
		return "–";
	}

	private void DrawUsageBar(SKCanvas canvas, float left, float right, float centerY, float fraction, float opacity, bool unavailable)
	{
		SKRect rect = new(left, centerY - 2f, right, centerY + 2f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(51f * opacity));
		DrawRoundRect(canvas, rect, 2f, _fillPaint);
		if (!unavailable && !(fraction <= 0.005f))
		{
			SKColor color = fraction > 0.9f ? _removeRed : fraction > 0.7f ? _pinOrange : GetAccentColor();
			_fillPaint.Color = color.WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, new SKRect(left, rect.Top, left + rect.Width * Math.Clamp(fraction, 0f, 1f), rect.Bottom), 2f, _fillPaint);
		}
	}

	private void DrawFrameGraph(SKCanvas canvas, float left, float centerY, FrameTimeGraph? graph, float opacity, byte unitAlpha, bool useCache)
	{
		float bottom = centerY + 7f;
		_frameGraphStrokePaint.ImageFilter = ClearSurface ? _overlayTextShadow : null;
		_frameGraphStrokePaint.StrokeWidth = 1f;
		_frameGraphStrokePaint.Color = GetMutedTextColor(64, opacity);
		canvas.DrawLine(left, bottom, left + 56f, bottom, _frameGraphStrokePaint);
		if (graph is not null)
		{
			IReadOnlyList<float> columns = graph.Columns;
			if (columns != null && columns.Count > 1)
			{
				_frameGraphPath.Reset();
				float spacing = 56f / (float)(graph.Columns.Count - 1);
				bool connected = false;
				for (int index = 0; index < graph.Columns.Count; index++)
				{
					if (graph.Columns[index] <= 0f)
					{
						connected = false;
						continue;
					}
					float x = left + (float)index * spacing;
					float y = bottom - graph.ValueAt(index) * 14f;
					if (connected)
						_frameGraphPath.LineTo(x, y);
					else
						_frameGraphPath.MoveTo(x, y);
					connected = true;
				}
				_frameGraphStrokePaint.StrokeWidth = 1.25f;
				_frameGraphStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(224f * opacity));
				using var graphPath = _frameGraphPath.Detach();
				canvas.DrawPath(graphPath, _frameGraphStrokePaint);
			}
		}
		_frameGraphStrokePaint.ImageFilter = null;
		float valueLeft = left + 56f + 6f;
		string milliseconds = FormatFrameTimeValue(graph);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawOverlayText(canvas, milliseconds, valueLeft, centerY + 4f, SKTextAlign.Left, _monoCaptionFont, useCache);
		if (graph is not null)
		{
			_textPaint.Color = GetMutedTextColor((int)unitAlpha, opacity);
			DrawOverlayText(canvas, " ms", valueLeft + MeasureTextWidth(_monoCaptionFont, milliseconds), centerY + 4f, SKTextAlign.Left, _captionFont, useCache);
		}
	}

	internal override void ResetCaches(bool releaseSurfaces) => ClearGlyphAtlasCache();

	internal override void DisposeResources()
	{
		ClearGlyphAtlasCache();
		_frameGraphStrokePaint.Dispose();
		_frameGraphPath.Dispose();
		_overlayTextShadow.Dispose();
	}
}
