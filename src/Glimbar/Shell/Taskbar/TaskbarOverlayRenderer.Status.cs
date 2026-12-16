using System;
using System.Globalization;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float StatusStroke = 1.4f;
	private static readonly SKColor BatteryChargeFill = new(159, 216, 159);
	private SKRoundRect? _artworkClip;

	private static SKColor StatusColor => s_lightSurface ? new SKColor(28, 28, 30) : SKColors.White;

	private SKPoint GetQuickIconCenter(SKRect bounds, int index)
	{
		float offset = QuickGeometry.GetGlyphOffset(index);
		float halfSize = QuickGeometry.GetGlyphWidth(index) / 2f;
		return IsVertical
			? new SKPoint(bounds.MidX, bounds.Top + offset + halfSize)
			: new SKPoint(bounds.Left + offset + halfSize, bounds.MidY);
	}

	internal void DrawQuickStatus(SKCanvas canvas, SKRect bounds, QuickStatus status)
	{
		SKPoint network = GetQuickIconCenter(bounds, 0);
		bool connected = status.Network.Kind != NetworkKind.None
			&& (status.Network.Kind != NetworkKind.Wifi || status.Network.Bars > 0);
		DrawNetworkStatus(canvas, network.X, network.Y, status.Network,
			connected ? StatusColor : SecondaryColor);

		SKPoint volume = GetQuickIconCenter(bounds, 1);
		DrawVolumeStatus(canvas, volume.X, volume.Y, status.Volume, status.Muted);

		if (!status.HasBattery)
		{
			return;
		}
		DrawBatteryStatus(canvas, bounds, GetQuickIconCenter(bounds, 2), status);
	}

	private void DrawNetworkStatus(SKCanvas canvas, float centerX, float centerY, NetworkSnapshot network, SKColor color)
	{
		if (network.Kind == NetworkKind.Wifi)
		{
			DrawWifiStatus(canvas, centerX, centerY, network.Bars, color);
			return;
		}
		if (network.Kind == NetworkKind.Ethernet)
		{
			PrepareStatusStroke(color);
			canvas.DrawRoundRect(SKRect.Create(centerX - 6.7f, centerY - 5.3f, 13.4f, 9.4f), 1.8f, 1.8f, _strokePaint);
			canvas.DrawLine(centerX, centerY + 4.1f, centerX, centerY + 6f, _strokePaint);
			canvas.DrawLine(centerX - 3.8f, centerY + 6f, centerX + 3.8f, centerY + 6f, _strokePaint);
			return;
		}

		// A globe is Windows' fallback for wired/other adapters and no network.
		PrepareStatusStroke(color);
		canvas.DrawCircle(centerX, centerY, 6.3f, _strokePaint);
		canvas.DrawOval(SKRect.Create(centerX - 3f, centerY - 6.3f, 6f, 12.6f), _strokePaint);
		canvas.DrawLine(centerX - 6.3f, centerY, centerX + 6.3f, centerY, _strokePaint);
		canvas.DrawLine(centerX - 5.4f, centerY - 3f, centerX + 5.4f, centerY - 3f, _strokePaint);
		canvas.DrawLine(centerX - 5.4f, centerY + 3f, centerX + 5.4f, centerY + 3f, _strokePaint);
	}

	private void DrawWifiStatus(SKCanvas canvas, float centerX, float centerY, int bars, SKColor color)
	{
		float baseY = centerY + 4.9f;
		canvas.DrawCircle(centerX, baseY, 1.2f, Fill(color));
		PrepareStatusStroke(color);
		float[] radii = [3.4f, 5.8f, 8.2f];
		int arcs = bars <= 0 ? 3 : bars == 1 ? 1 : bars == 2 ? 2 : 3;
		for (int index = 0; index < arcs; index++)
		{
			float radius = radii[index];
			canvas.DrawArc(SKRect.Create(centerX - radius, baseY - radius, 2f * radius, 2f * radius),
				221f, 98f, false, _strokePaint);
		}
		if (bars <= 0)
		{
			canvas.DrawLine(centerX - 6.2f, centerY - 4.7f, centerX + 6.2f, centerY + 4.7f, _strokePaint);
		}
	}

	private void DrawVolumeStatus(SKCanvas canvas, float centerX, float centerY, float volume, bool muted)
	{
		PrepareStatusStroke(StatusColor);
		using (var builder = new SKPathBuilder())
		{
			builder.MoveTo(centerX - 7f, centerY - 2.2f);
			builder.LineTo(centerX - 4.2f, centerY - 2.2f);
			builder.LineTo(centerX - 0.4f, centerY - 5.7f);
			builder.LineTo(centerX - 0.4f, centerY + 5.7f);
			builder.LineTo(centerX - 4.2f, centerY + 2.2f);
			builder.LineTo(centerX - 7f, centerY + 2.2f);
			builder.Close();
			using SKPath speaker = builder.Detach();
			canvas.DrawPath(speaker, _strokePaint);
		}

		if (muted)
		{
			canvas.DrawLine(centerX + 1.7f, centerY - 2.7f, centerX + 6.3f, centerY + 2.7f, _strokePaint);
			canvas.DrawLine(centerX + 6.3f, centerY - 2.7f, centerX + 1.7f, centerY + 2.7f, _strokePaint);
			return;
		}
		if (volume <= 0.001f)
		{
			return;
		}
		float[] radii = [4.3f, 7.2f];
		int waves = volume < 0.34f ? 1 : 2;
		for (int index = 0; index < waves; index++)
		{
			float radius = radii[index];
			canvas.DrawArc(SKRect.Create(centerX - radius + 0.2f, centerY - radius, 2f * radius, 2f * radius),
				-47f, 94f, false, _strokePaint);
		}
	}

	private void DrawBatteryStatus(SKCanvas canvas, SKRect bounds, SKPoint center, QuickStatus status)
	{
		int percent = Math.Clamp(status.BatteryPercent, 0, 100);
		bool powered = status.Charging || status.PluggedIn;
		SKColor color = percent <= 15 && !powered ? new SKColor(255, 159, 10) : StatusColor;
		var outer = SKRect.Create(center.X - 8.2f, center.Y - 4.7f, 16.4f, 9.4f);
		var rim = SKRect.Inflate(outer, -StatusStroke / 2f, -StatusStroke / 2f);
		var inner = SKRect.Inflate(outer, -2.3f, -2.3f);
		float fraction = percent / 100f;
		if (fraction > 0f)
		{
			var clip = new SKRoundRect();
			clip.SetRect(inner, 1.3f, 1.3f);
			int saved = canvas.Save();
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, true);
			canvas.DrawRect(SKRect.Create(inner.Left, inner.Top, inner.Width * fraction, inner.Height),
				Fill(powered ? BatteryChargeFill : color));
			canvas.RestoreToCount(saved);
		}

		PrepareStatusStroke(color);
		canvas.DrawRoundRect(rim, 2.5f, 2.5f, _strokePaint);
		canvas.DrawRoundRect(SKRect.Create(outer.Right + 1.2f, center.Y - 2.1f, 1.9f, 4.2f), 0.95f, 0.95f, Fill(color));
		if (powered)
		{
			using var builder = new SKPathBuilder();
			builder.MoveTo(center.X + 0.6f, center.Y - 7.1f);
			builder.LineTo(center.X - 2.6f, center.Y - 1.9f);
			builder.LineTo(center.X - 0.3f, center.Y - 1.9f);
			builder.LineTo(center.X - 0.9f, center.Y + 3.2f);
			builder.LineTo(center.X + 2.8f, center.Y - 2.4f);
			builder.LineTo(center.X + 0.4f, center.Y - 2.4f);
			builder.Close();
			using SKPath bolt = builder.Detach();
			SKColor backdrop = s_lightSurface ? SKColors.White : new SKColor(Theme.Pill.Red, Theme.Pill.Green, Theme.Pill.Blue);
			_strokePaint.Color = backdrop;
			_strokePaint.StrokeWidth = 1.2f;
			_strokePaint.Style = SKPaintStyle.Stroke;
			_strokePaint.StrokeCap = SKStrokeCap.Round;
			_strokePaint.StrokeJoin = SKStrokeJoin.Round;
			canvas.DrawPath(bolt, _strokePaint);
			canvas.DrawPath(bolt, Fill(color));
		}

		string label = percent.ToString(CultureInfo.InvariantCulture) + "%";
		SKFontMetrics metrics = _secondaryFont.Metrics;
		float labelCenterY = IsVertical
			? bounds.Top + QuickGeometry.GetGlyphOffset(2) + QuickGeometry.BatteryGlyph + QuickGeometry.BatteryLabelGap
				+ (metrics.Descent - metrics.Ascent) / 2f
			: bounds.MidY;
		float labelX = IsVertical ? bounds.MidX : bounds.Left + QuickGeometry.GetBatteryLabelOffset();
		DrawText(canvas, label, labelX, labelCenterY - (metrics.Ascent + metrics.Descent) / 2f, _secondaryFont, StatusColor,
			IsVertical ? SKTextAlign.Center : SKTextAlign.Left);
	}

	private void PrepareStatusStroke(SKColor color)
	{
		_strokePaint.Color = color;
		_strokePaint.StrokeWidth = StatusStroke;
		_strokePaint.Style = SKPaintStyle.Stroke;
		_strokePaint.StrokeCap = SKStrokeCap.Round;
		_strokePaint.StrokeJoin = SKStrokeJoin.Round;
		_strokePaint.IsAntialias = true;
	}

	private void DrawTimer(SKCanvas canvas, SKRect bounds, string timer)
	{
		if (IsVertical)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Timer, bounds.MidX, bounds.MidY - 9f, TimerIconSize, Theme.Accent);
			DrawText(canvas, timer, bounds.MidX, bounds.MidY + 14f, _timerFont, PrimaryColor);
			return;
		}
		float left = bounds.Left + TextInset;
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Timer, left + TimerIconSize / 2f, bounds.MidY, TimerIconSize, Theme.Accent);
		DrawText(canvas, timer, left + TimerIconSize + TimerTextGap, bounds.MidY + _timerFont.Size * 0.36f,
			_timerFont, PrimaryColor, SKTextAlign.Left);
	}

	private void DrawMedia(SKCanvas canvas, SKRect bounds, TaskbarExtras extras)
	{
		bool vertical = IsVertical;
		SKRect artwork = SnapIconBounds(vertical
			? SKRect.Create(bounds.MidX - 14f, bounds.Top + 4f, 28f, 28f)
			: SKRect.Create(bounds.Left + 6f, bounds.MidY - 14f, 28f, 28f));
		DrawMediaArtwork(canvas, artwork, extras.Artwork);
		float x = vertical ? bounds.MidX : artwork.Right + 11f;
		float y = vertical ? artwork.Bottom + 11f : bounds.MidY;
		IconPainter.DrawCenteredIcon(canvas, extras.Playing ? GlimbarIcon.Pause : GlimbarIcon.Play, x, y, 14f, PrimaryColor, true);
	}

	private void DrawMediaArtwork(SKCanvas canvas, SKRect bounds, SKImage? artwork)
	{
		if (artwork == null)
		{
			canvas.DrawRoundRect(bounds, 7f, 7f, Fill(ContrastColor.WithAlpha(34)));
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, bounds.MidX, bounds.MidY, 14f, SecondaryColor);
			return;
		}
		_artworkClip ??= new SKRoundRect();
		_artworkClip.SetRect(bounds, 7f, 7f);
		using var restore = new CanvasState(canvas);
		canvas.ClipRoundRect(_artworkClip, SKClipOperation.Intersect, antialias: true);
		ImagePainter.DrawCropped(canvas, artwork, bounds, new SKSamplingOptions(SKCubicResampler.Mitchell));
	}
}
