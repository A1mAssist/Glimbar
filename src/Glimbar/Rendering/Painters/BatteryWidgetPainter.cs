using System;
using System.Collections.Generic;
using Glimbar.Core.Devices;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class BatteryWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private SKPathBuilder? _arcBuilder;
	private readonly List<(GlimbarIcon Icon, string Name, int Percent, bool Charging, bool Stale)> _entries = new(6);
	private readonly SKPoint[] _centers = new SKPoint[6];

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, SKPoint? pointer)
	{
		List<(GlimbarIcon Icon, string Name, int Percent, bool Charging, bool Stale)> batteries = _entries;
		batteries.Clear();
		PowerSnapshot power = content.Controls.Power;
		if (power.HasBattery)
		{
			batteries.Add((GlimbarIcon.Monitor, GlimbarLocalization.Translate("This PC"), power.Percent, power.IsCharging, false));
		}
		foreach (BluetoothDeviceInfo device in content.Extras.Devices ?? Array.Empty<BluetoothDeviceInfo>())
		{
			if (device.BatteryPercent is int batteryPercent)
			{
				batteries.Add((GetBluetoothDeviceIcon(device), device.Name, batteryPercent, device.Charging, device.Stale));
			}
		}
		if (batteries.Count == 0)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Battery, bounds.MidX, bounds.MidY - 8f, 18f, GetMutedTextColor(153, opacity));
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("No batteries to show"), _captionFont, bounds.Width - 20f), bounds.MidX, bounds.MidY + 16f, SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}
		int visibleCount = Math.Min(6, batteries.Count);
		int rowCount = ((visibleCount <= 3) ? 1 : 2);
		SKRect grid = new SKRect(bounds.Left + 10f, bounds.Top + 10f, bounds.Right - 10f, bounds.Bottom - 10f - 16f);
		float cellWidth = grid.Width / 3f;
		float cellHeight = grid.Height / (float)rowCount;
		float ringRadius = MathF.Min(15f, MathF.Min(cellWidth, cellHeight) * 0.36f);
		SKPoint[] centers = _centers;
		int? hoveredIndex = null;
		for (int slot = 0; slot < visibleCount; slot++)
		{
			int row = slot / 3;
			int itemsInRow = ((row == 0) ? Math.Min(3, visibleCount) : (visibleCount - 3));
			centers[slot] = new SKPoint(grid.MidX + ((float)(slot % 3) - (float)(itemsInRow - 1) / 2f) * cellWidth, grid.Top + cellHeight * ((float)row + 0.5f));
			if (pointer is SKPoint pointerPosition && SKPoint.Distance(pointerPosition, centers[slot]) <= ringRadius + 6f)
			{
				hoveredIndex = slot;
			}
		}
		SKStrokeCap previousCap = _hairlineStrokePaint.StrokeCap;
		_hairlineStrokePaint.StrokeWidth = 2.2f;
		_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
		for (int index = 0; index < visibleCount; index++)
		{
			var (icon, _, percent, charging, stale) = batteries[index];
			float centerX = centers[index].X;
			float centerY = centers[index].Y;
			float deviceOpacity = opacity * (hoveredIndex.HasValue && hoveredIndex != index ? 0.4f : 1f) * (stale ? 0.45f : 1f);
			bool lowBattery = percent <= 20 && !charging;
			SKColor ringColor = charging ? _liveGreen : lowBattery ? _removeRed : GetForegroundColor();
			_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(34f * deviceOpacity));
			canvas.DrawCircle(centerX, centerY, ringRadius, _hairlineStrokePaint);
			float sweepDegrees = 360f * (float)Math.Clamp(percent, 0, 100) / 100f;
			if (sweepDegrees > 0f)
			{
				_hairlineStrokePaint.Color = ringColor.WithAlpha((byte)(230f * deviceOpacity));
				var builder = _arcBuilder ??= new SKPathBuilder();
				builder.Reset();
				builder.AddArc(new SKRect(centerX - ringRadius, centerY - ringRadius, centerX + ringRadius, centerY + ringRadius), -90f, sweepDegrees);
				using SKPath chargeArc = builder.Detach();
				canvas.DrawPath(chargeArc, _hairlineStrokePaint);
			}
			IconPainter.DrawCenteredIcon(canvas, icon, centerX, centerY, ringRadius * 0.95f, (charging ? _liveGreen : GetForegroundColor()).WithAlpha((byte)(216f * deviceOpacity)));
			if (charging)
			{
				float badgeRadius = ringRadius * 0.42f;
				float badgeY = centerY + ringRadius;
				_fillPaint.Color = new SKColor(18, 18, 22).WithAlpha((byte)(255f * deviceOpacity));
				canvas.DrawCircle(centerX, badgeY, badgeRadius + 1.5f, _fillPaint);
				_fillPaint.Color = _liveGreen.WithAlpha((byte)(255f * deviceOpacity));
				canvas.DrawCircle(centerX, badgeY, badgeRadius, _fillPaint);
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Zap, centerX, badgeY, badgeRadius * 1.25f, new SKColor(16, 16, 18).WithAlpha((byte)(255f * deviceOpacity)));
			}
		}
		_hairlineStrokePaint.StrokeCap = previousCap;
		if (hoveredIndex is int selectedIndex)
		{
			var (_, deviceName, hoveredPercent, _, stale) = batteries[selectedIndex];
			string percentSuffix = $" · {hoveredPercent}%";
			if (stale) percentSuffix += " · " + GlimbarLocalization.Translate("Last known");
			string label = EllipsizeText(deviceName, _captionFont, bounds.Width - 20f - MeasureTextWidth(_captionFont, percentSuffix)) + percentSuffix;
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, label, bounds.MidX, bounds.Bottom - 10f - 3f, SKTextAlign.Center, _captionFont, _textPaint);
		}
	}

	private static GlimbarIcon GetBluetoothDeviceIcon(BluetoothDeviceInfo device)
	{
		if (!device.IsAudio)
		{
			return GetBatteryDeviceIcon(device.Kind);
		}
		return GlimbarIcon.Headphones;
	}

	internal static GlimbarIcon GetBatteryDeviceIcon(BatteryDevice device)
	{
		return device switch
		{
			BatteryDevice.Mouse => GlimbarIcon.Mouse,
			BatteryDevice.Keyboard => GlimbarIcon.Keyboard,
			BatteryDevice.Controller => GlimbarIcon.Gamepad,
			BatteryDevice.Phone => GlimbarIcon.Smartphone,
			BatteryDevice.Audio => GlimbarIcon.Headphones,
			_ => GlimbarIcon.Bluetooth,
		};
	}

	internal override void DisposeResources()
	{
		_arcBuilder?.Dispose();
		_arcBuilder = null;
	}
}
