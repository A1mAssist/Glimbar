using System;
using System.Globalization;
using Glimbar.Core.Media;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float StatusStroke = 1.4f;
	private static readonly float[] WifiArcRadii = [3.4f, 5.8f, 8.2f];
	private static readonly float[] MenuWifiArcRadii = [3.4f, 6.3f, 9.2f];
	private static readonly float[] VolumeArcRadii = [4.0f, 6.6f, 9.2f];
	private SKRoundRect? _artworkClip;
	private SKPath? _volumePath;
	private readonly VolumeGlyphTransition _volumeGlyph = new();
	private float _volumeTargetLevel;
	private bool _volumeTargetMuted;
	private int _batteryLabelPercent = int.MinValue;
	private string _batteryLabel = "";
	private readonly record struct QuickSlotCacheKey(
		QuickStatus Status, bool Vertical, bool LightSurface, bool Chroma, SKColor Pill,
		float SlotWidth, float Height, float RenderScale, float ScaleBucket,
		float VolumeSilent, float VolumeHigh, float VolumeTop, int FontEpoch);
	private SKImage? _quickSlotImage;
	private QuickSlotCacheKey? _quickSlotKey;

	private SKColor StatusColor => _lightSurface ? new SKColor(28, 28, 30) : SKColors.White;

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
		DrawBatteryStatus(canvas, bounds, status);
	}

	private void DrawQuickSlot(SKCanvas canvas, SKRect bounds, QuickStatus status, float slotWidth)
	{
		if (!(slotWidth > 0f) || bounds.Width <= slotWidth + 0.01f)
		{
			DrawQuickSlotContent(canvas, SKRect.Create(bounds.MidX - slotWidth / 2f, bounds.Top, slotWidth, bounds.Height), status, slotWidth, 1f);
			return;
		}
		float scale = bounds.Width / slotWidth;
		using var restore = new CanvasState(canvas);
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		var content = SKRect.Create(bounds.MidX - slotWidth / 2f, bounds.Top, slotWidth, bounds.Height);
		DrawQuickSlotContent(canvas, content, status, slotWidth, scale);
	}

	private void DrawQuickSlotContent(SKCanvas canvas, SKRect bounds, QuickStatus status, float slotWidth, float scale)
	{
		if (slotWidth <= 0f || !(bounds.Height > 0f) || _volumeGlyph.IsAnimating)
		{
			DrawQuickStatus(canvas, bounds, status);
			return;
		}
		float bucket = Math.Clamp(MathF.Ceiling(MathF.Max(1f, scale) * 10f) / 10f, 1f, 1.7f);
		var key = new QuickSlotCacheKey(status, IsVertical, _lightSurface, _hasChroma, Theme.Pill,
			slotWidth, bounds.Height, _renderScale, bucket, _volumeGlyph.SilentAmount, _volumeGlyph.HighAmount, _volumeGlyph.TopAmount, _fontEpoch);
		if (_quickSlotImage is null || _quickSlotKey != key)
		{
			_quickSlotImage?.Dispose();
			_quickSlotImage = null;
			_quickSlotKey = key;
			_quickSlotImage = RenderQuickSlotImage(status, slotWidth, bounds.Height, bucket);
		}
		if (_quickSlotImage is null)
		{
			DrawQuickStatus(canvas, bounds, status);
			return;
		}
		canvas.DrawImage(_quickSlotImage, bounds, new SKSamplingOptions(SKFilterMode.Linear), null);
	}

	private SKImage? RenderQuickSlotImage(QuickStatus status, float slotWidth, float height, float bucket)
	{
		float pixelScale = MathF.Max(0.1f, _renderScale * bucket);
		int width = Math.Max(1, (int)MathF.Ceiling(slotWidth * pixelScale));
		int pixelHeight = Math.Max(1, (int)MathF.Ceiling(height * pixelScale));
		if (width > 4096 || pixelHeight > 4096)
		{
			return null;
		}
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(width, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface is null)
		{
			return null;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Scale(pixelScale);
		DrawQuickStatus(target, SKRect.Create(0f, 0f, slotWidth, height), status);
		return surface.Snapshot();
	}

	private void DisposeQuickSlotCache()
	{
		_quickSlotImage?.Dispose();
		_quickSlotImage = null;
		_quickSlotKey = null;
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
		bool menu = Edge == IslandSide.Top;
		float baseY = centerY + (menu ? 4.4f : 4.9f);
		var radii = menu ? MenuWifiArcRadii : WifiArcRadii;
		canvas.DrawCircle(centerX, baseY, 1.2f, Fill(color));
		PrepareStatusStroke(color);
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
#pragma warning disable CS0618 // Reuse one native path instead of building one for every hover frame.
		SKPath speaker = _volumePath ??= new SKPath();
		speaker.Rewind();
		speaker.MoveTo(centerX - 7f, centerY - 2.2f);
		speaker.LineTo(centerX - 4.2f, centerY - 2.2f);
		speaker.LineTo(centerX - 0.4f, centerY - 5.7f);
		speaker.LineTo(centerX - 0.4f, centerY + 5.7f);
		speaker.LineTo(centerX - 4.2f, centerY + 2.2f);
		speaker.LineTo(centerX - 7f, centerY + 2.2f);
		speaker.Close();
#pragma warning restore CS0618
		canvas.DrawPath(speaker, _strokePaint);

		float silent = _volumeGlyph.SilentWeight;
		if (silent > 0.003f)
		{
			PrepareStatusStroke(StatusColor.WithAlpha((byte)MathF.Round(StatusColor.Alpha * silent)));
			float scale = 0.8f + 0.2f * silent;
			float arm = 2.75f * scale;
			float x = centerX + 4.3f;
			canvas.DrawLine(x - arm, centerY - arm, x + arm, centerY + arm, _strokePaint);
			canvas.DrawLine(x + arm, centerY - arm, x - arm, centerY + arm, _strokePaint);
		}
		float audible = 1f - silent;
		if (audible <= 0.003f)
		{
			return;
		}
		float high = _volumeGlyph.HighAmount;
		DrawWave(canvas, centerX, centerY, VolumeArcRadii[0] * (0.78f + 0.22f * audible), audible);
		float secondWave = audible * high;
		if (secondWave > 0.003f)
		{
			DrawWave(canvas, centerX, centerY, VolumeArcRadii[1] * (0.7f + 0.3f * high), secondWave);
		}
		float top = _volumeGlyph.TopAmount;
		float thirdWave = audible * top;
		if (thirdWave > 0.003f)
		{
			DrawWave(canvas, centerX, centerY, VolumeArcRadii[2] * (0.7f + 0.3f * top), thirdWave);
		}
	}

	private void DrawWave(SKCanvas canvas, float centerX, float centerY, float radius, float weight)
	{
		PrepareStatusStroke(StatusColor.WithAlpha((byte)MathF.Round(StatusColor.Alpha * Math.Clamp(weight, 0f, 1f))));
		canvas.DrawArc(SKRect.Create(centerX - radius + 0.2f, centerY - radius, 2f * radius, 2f * radius),
			-47f, 94f, false, _strokePaint);
	}

	private void DrawBatteryStatus(SKCanvas canvas, SKRect bounds, QuickStatus status)
	{
		int percent = Math.Clamp(status.BatteryPercent, 0, 100);
		if (_batteryLabelPercent != percent)
		{
			_batteryLabelPercent = percent;
			_batteryLabel = percent.ToString(CultureInfo.InvariantCulture) + "%";
		}
		// In the menu the battery and percentage share their own centered target.
		bool label = Edge != IslandSide.Top || ShowMenuBatteryLevel(status);
		var center = Edge == IslandSide.Top
			? new SKPoint(bounds.MidX - (label ? (QuickGeometry.BatteryLabelGap + MeasureText(_batteryLabel, _secondaryFont)) / 2f : 0f), bounds.MidY)
			: GetQuickIconCenter(bounds, 2);
		bool powered = status.Charging || status.PluggedIn;
		SKColor color = percent <= 15 && !powered
			? Edge == IslandSide.Top && _lightSurface ? new SKColor(160, 57, 0) : new SKColor(255, 159, 10)
			: StatusColor;
		SKColor backdrop = _lightSurface ? SKColors.White : new SKColor(Theme.Pill.Red, Theme.Pill.Green, Theme.Pill.Blue);
		BatteryGlyphPainter.Draw(canvas, center, 1f, percent, powered, color, BatteryGlyphPainter.ChargeFill,
			backdrop, _fillPaint, _strokePaint);
		if (!label) return;

		SKFontMetrics metrics = _secondaryFont.Metrics;
		float labelCenterY = IsVertical
			? bounds.Top + QuickGeometry.GetGlyphOffset(2) + QuickGeometry.BatteryGlyph + QuickGeometry.BatteryLabelGap
				+ (metrics.Descent - metrics.Ascent) / 2f
			: bounds.MidY;
		float labelX = IsVertical ? bounds.MidX : center.X + QuickGeometry.BatteryGlyph / 2f + QuickGeometry.BatteryLabelGap;
		DrawText(canvas, _batteryLabel, labelX, labelCenterY - (metrics.Ascent + metrics.Descent) / 2f, _secondaryFont, StatusColor,
			IsVertical ? SKTextAlign.Center : SKTextAlign.Left);
	}

	private void PrepareStatusStroke(SKColor color)
	{
		_strokePaint.Color = color;
		_strokePaint.StrokeWidth = Edge == IslandSide.Top ? 1.32f : StatusStroke;
		_strokePaint.Style = SKPaintStyle.Stroke;
		_strokePaint.StrokeCap = SKStrokeCap.Round;
		_strokePaint.StrokeJoin = SKStrokeJoin.Round;
		_strokePaint.IsAntialias = true;
	}

	private float TimerInset => Edge == IslandSide.Top ? QuickGeometry.Inset : TextInset;

	private void DrawTimer(SKCanvas canvas, SKRect bounds, string timer, bool paused)
	{
		SKColor iconColor = paused ? SecondaryColor : Edge == IslandSide.Top ? StatusColor : Theme.Accent;
		SKColor textColor = paused ? SecondaryColor : PrimaryColor;
		GlimbarIcon icon = paused ? GlimbarIcon.Pause : GlimbarIcon.Timer;
		if (IsVertical)
		{
			IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY - 9f, TimerIconSize, iconColor);
			DrawText(canvas, timer, bounds.MidX, bounds.MidY + 14f, _timerFont, textColor);
			return;
		}
		float left = bounds.Left + TimerInset;
		IconPainter.DrawCenteredIcon(canvas, icon, left + TimerIconSize / 2f, bounds.MidY, TimerIconSize, iconColor);
		DrawText(canvas, timer, left + TimerIconSize + TimerTextGap, bounds.MidY + _timerFont.Size * 0.36f,
			_timerFont, textColor, SKTextAlign.Left);
	}

	private void DrawMedia(SKCanvas canvas, SKRect bounds, TaskbarExtras extras)
	{
		var icon = extras.Playing ? GlimbarIcon.Pause : GlimbarIcon.Play;
		if (Edge == IslandSide.Top)
		{
			// The island owns the cover; the menu only needs the transport.
			PrepareStatusStroke(PrimaryColor);
			canvas.DrawCircle(bounds.MidX, bounds.MidY, 7.25f, _strokePaint);
			IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, 12f, PrimaryColor, true);
			return;
		}
		bool vertical = IsVertical;
		SKRect artwork = SnapIconBounds(vertical
			? SKRect.Create(bounds.MidX - 14f, bounds.Top + 4f, 28f, 28f)
			: SKRect.Create(bounds.Left + 6f, bounds.MidY - 14f, 28f, 28f));
		DrawMediaArtwork(canvas, artwork, extras.Artwork);
		float x = vertical ? bounds.MidX : artwork.Right + 11f;
		float y = vertical ? artwork.Bottom + 11f : bounds.MidY;
		IconPainter.DrawCenteredIcon(canvas, icon, x, y, 14f, PrimaryColor, true);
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
