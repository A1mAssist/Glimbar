using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class NetworkWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	internal void DrawPing(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		PingStats ping = extras.Ping ?? global::Glimbar.Core.Widgets.Data.PingStats.Empty;
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		DrawWidgetCornerLabel(canvas, EllipsizeText(extras.PingHost, _captionFont, 80f), right, bounds, opacity);
		if (!ping.HasData)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Pinging…"), _captionFont, right - left), left, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		string latency = ping.Last?.ToString("0") ?? "—";
		_textPaint.Color = ((ping.Quality == PingQuality.Lost) ? _removeRed : GetForegroundColor()).WithAlpha((byte)(255f * opacity));
		DrawText(canvas, latency, left, bounds.Top + 31f, SKTextAlign.Left, _monoTitleFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, (!ping.Last.HasValue) ? GlimbarLocalization.Translate("lost") : "ms", left + MeasureTextWidth(_monoTitleFont, latency) + 4f, bounds.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
		string summary = $"±{ping.Jitter.GetValueOrDefault():0}  ·  {ping.Loss:0}% {GlimbarLocalization.Translate("lost")}";
		DrawText(canvas, summary, right, bounds.Top + 34f, SKTextAlign.Right, _captionFont, _textPaint);
		SKRect chart = new(left, bounds.Bottom - 22f, right, bounds.Bottom - 7f);
		IReadOnlyList<double?> samples = ping.Samples;
		double chartMax = Math.Max(60.0, samples.Max() ?? 0.0);
		float columnWidth = chart.Width / PingStats.MaxSamples;
		for (int index = 0; index < samples.Count; index++)
		{
			float columnLeft = chart.Right - (float)(samples.Count - index) * columnWidth;
			if (samples[index] is double sample)
			{
				float barHeight = MathF.Max(1.5f, chart.Height * (float)(sample / chartMax));
				_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((float)((sample >= 100.0) ? 230 : 115) * opacity));
				canvas.DrawRect(columnLeft + 0.5f, chart.Bottom - barHeight, columnWidth - 1f, barHeight, _fillPaint);
			}
			else
			{
				_fillPaint.Color = _removeRed.WithAlpha((byte)(255f * opacity));
				canvas.DrawRect(columnLeft + 0.5f, chart.Top, columnWidth - 1f, 3f, _fillPaint);
			}
		}
	}

	internal void DrawWebsiteStatus(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		IReadOnlyList<SiteStatus> sites = extras.Sites ?? Array.Empty<SiteStatus>();
		if (sites.Count == 0)
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Globe, GlimbarLocalization.Translate("Add sites to watch in Settings"), opacity);
			return;
		}
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		int visibleCount = Math.Min(3, sites.Count);
		float rowHeight = MathF.Min(20f, (bounds.Height - 22f) / (float)Math.Max(1, visibleCount - 1));
		float firstY = ((visibleCount == 1) ? bounds.MidY : (bounds.MidY - rowHeight * (float)(visibleCount - 1) / 2f));
		for (int index = 0; index < visibleCount; index++)
		{
			SiteStatus site = sites[index];
			float rowY = firstY + (float)index * rowHeight;
			SiteCheck? check = site.Last;
			_fillPaint.Color = ((check is not null && !check.Up) ? _removeRed.WithAlpha((byte)(255f * opacity)) : GetMutedTextColor((check is null) ? 64 : 176, opacity));
			canvas.DrawCircle(left + 3.5f, rowY, 3.5f, _fillPaint);
			string status = check switch
			{
				null => "…",
				{ Up: true } => $"{check.Milliseconds:0} ms",
				_ => check.Status?.ToString() ?? GlimbarLocalization.Translate("down"),
			};
			string uptime = site.Uptime is double percent ? $"{percent:0}%" : "";
			float uptimeWidth = MeasureTextWidth(_captionFont, "100%");
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, uptime, right, rowY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
			_textPaint.Color = ((check is not null && !check.Up) ? _removeRed : GetForegroundColor()).WithAlpha((byte)(255f * opacity));
			float statusRight = right - uptimeWidth - 8f;
			DrawText(canvas, status, statusRight, rowY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, EllipsizeText(TextLinkParser.GetDisplayHost(site.Site), _captionFont, statusRight - MeasureTextWidth(_monoCaptionFont, status) - 8f - (left + 12f)), left + 12f, rowY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			RegisterHit(IslandHit.SiteOpen, new SKRect(bounds.Left, rowY - rowHeight / 2f, bounds.Right, rowY + rowHeight / 2f), index);
		}
	}
}
