using System;
using System.Linq;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawPowerStatus(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity)
	{
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(16f)), _fillPaint);
		SKPoint iconCenter = new SKPoint(bounds.Left + 19f, bounds.Top + 18f);
		if (!controls.Power.HasBattery)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(26f * opacity));
			canvas.DrawCircle(iconCenter, 11.5f, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Zap, iconCenter.X, iconCenter.Y, 13f, GetForegroundColor().WithAlpha((byte)(224f * opacity)));
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Power"), bounds.Left + 9f, bounds.Bottom - 17f, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Mains"), bounds.Left + 9f, bounds.Bottom - 6f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		bool pluggedIn = controls.Power.IsCharging || controls.Power.OnAc;
		SKColor batteryColor = GetBatteryColor(controls.Power.Percent, pluggedIn);
		_fillPaint.Color = batteryColor.WithAlpha((byte)(51f * opacity));
		canvas.DrawCircle(iconCenter, 11.5f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, pluggedIn ? GlimbarIcon.BatteryCharging : GlimbarIcon.Battery, iconCenter.X, iconCenter.Y, 14f, batteryColor.WithAlpha((byte)(255f * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, $"{controls.Power.Percent}%", bounds.Left + 9f, bounds.Bottom - 17f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		string status;
		if (controls.Power.OnAc)
		{
			status = (controls.Power.IsCharging ? GlimbarLocalization.Translate("Charging") : GlimbarLocalization.Translate("Plugged in"));
		}
		else
		{
			status = ((controls.BatteryDetail.Length > 0) ? controls.BatteryDetail : GlimbarLocalization.Translate("On battery"));
		}
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, EllipsizeText(status, _captionFont, bounds.Width - 16f), bounds.Left + 9f, bounds.Bottom - 6f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawPowerPlanChips(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity, SKPoint? pointer)
	{
		if (controls.Plans is { } plans)
		{
			var names = plans.Named.Select(plan => plan.Name);
			if (plans.More)
			{
				names = names.Append(GlimbarLocalization.Translate("More"));
			}
			DrawSegmentedControl(canvas, bounds, names.ToArray(), plans.Selected, IslandHit.PowerPlanChip, opacity, pointer);
			return;
		}

		if (controls.PowerMode.Length == 0)
		{
			return;
		}
		var modes = PowerModeService.ModeOptions;
		int selectedIndex = 0;
		string[] labels = new string[modes.Length];
		for (int index = 0; index < modes.Length; index++)
		{
			var (name, label) = modes[index];
			labels[index] = GlimbarLocalization.Translate(label);
			if (controls.PowerMode == name || (controls.PowerMode == "Better performance" && name == "Balanced"))
			{
				selectedIndex = index;
			}
		}
		DrawSegmentedControl(canvas, bounds, labels, selectedIndex, IslandHit.PowerModeChip, opacity, pointer);
	}

	private void DrawSegmentedControl(SKCanvas canvas, SKRect bounds, string[] labels, int selectedIndex, IslandHit hit, float opacity, SKPoint? pointer)
	{
		int optionCount = labels.Length;
		if (selectedIndex < 0)
		{
			_selectedPowerPlanPosition = -1f;
		}
		else if (_selectedPowerPlanPosition < 0f || _selectedPowerPlanPosition > (float)(optionCount - 1))
		{
			_selectedPowerPlanPosition = selectedIndex;
		}
		if (selectedIndex >= 0)
		{
			_selectedPowerPlanPosition = EaseValueTowardsTarget(_selectedPowerPlanPosition, selectedIndex, 14f, _frameDeltaSeconds);
			if (IsAnimationPending(_selectedPowerPlanPosition, selectedIndex))
			{
				NeedsRedraw = true;
			}
			else
			{
				_selectedPowerPlanPosition = selectedIndex;
			}
		}
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(16f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(13f)), _fillPaint);
		float optionWidth = bounds.Width / (float)optionCount;
		if (selectedIndex >= 0)
		{
			SKRect rect = SKRect.Create(bounds.Left + _selectedPowerPlanPosition * optionWidth + 3f, bounds.Top + 3f, optionWidth - 6f, bounds.Height - 6f);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(rect, ScaleByPanelFactor(10f)), _fillPaint);
		}
		for (int index = 0; index < optionCount; index++)
		{
			SKRect optionBounds = SKRect.Create(bounds.Left + (float)index * optionWidth, bounds.Top, optionWidth, bounds.Height);
			bool selected = selectedIndex >= 0 && MathF.Abs((float)index - _selectedPowerPlanPosition) < 0.5f;
			if (!selected)
			{
				DrawHoverHighlight(canvas, SKRect.Inflate(optionBounds, -3f, -3f), 10f, GetHitAlpha(hit, IsPointInRect(pointer, optionBounds), index) * 0.6f, opacity);
			}
			_textPaint.Color = (selected ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((float)(selected ? 255 : 176) * opacity));
			DrawText(canvas, EllipsizeText(labels[index], _captionFont, optionBounds.Width - 14f), optionBounds.MidX, optionBounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
			RegisterHit(hit, optionBounds, index);
		}
	}

	internal static SKColor GetBatteryColor(int percent, bool charging)
	{
		if (!charging && percent <= 50)
		{
			if (percent <= 20)
			{
				return _removeRed;
			}
			return _batteryMediumYellow;
		}
		return _liveGreen;
	}
}
