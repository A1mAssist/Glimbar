using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Formatting;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class ControlsPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private static readonly SKColor _focusPurple = new(191, 90, 242);
	private static readonly SKColor _batteryMediumYellow = new(byte.MaxValue, 214, 10);
	private float _controlListExpansion;
	private float _controlListOffset = float.NaN;
	private ControlListKind _lastControlListKind;
	private float _selectedPowerPlanPosition = -1f;
	private readonly VolumeGlyphTransition _volumeGlyph = new();

	[StructLayout(LayoutKind.Auto)]
	private struct TileGridLayout
	{
		public float GridLeft;
		public float TileWidth;
		public SKRect ContentBounds;
		public float TileHeight;
	}

	internal (float Content, float Viewport) ControlListScrollMetrics { get; private set; }

	internal void DrawPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		const float sliderWidth = 56f;
		const float gridHeight = 120f;
		const float gap = 8f;
		const float chipsHeight = 32f;
		SKRect panel = new(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		ControlsState state = content.Controls;
		SKPoint? pointer = GetPanelPointer();
		VolumeSnapshot currentVolume = state.Volume;
		_volumeGlyph.Advance(_frameDeltaSeconds, Math.Clamp(currentVolume.Level, 0f, 1f), currentVolume.Muted,
			ReduceMotion || _renderingWidget);
		if (_volumeGlyph.IsAnimating)
			RequestAnimationFrameIfMotionEnabled("ControlsVolumeGlyph");
		bool listOpen = content.ControlList.Kind != ControlListKind.None;
		float target = listOpen ? 1f : 0f;
		_controlListExpansion = ReduceMotion || _renderingWidget
			? target
			: EaseValueTowardsTarget(_controlListExpansion, target, 16f, _frameDeltaSeconds);
		if (IsAnimationPending(_controlListExpansion, target))
			RequestRedraw();
		else
			_controlListExpansion = target;
		float sliderHeight = gridHeight + (gap + chipsHeight) * _controlListExpansion;
		SKRect brightnessBounds = SKRect.Create(panel.Left, panel.Top, sliderWidth, sliderHeight);
		var brightness = state.Brightness;
		DrawSliderControl(canvas, brightnessBounds, IslandHit.BrightnessSlider,
			brightness.Available ? brightness.Percent / 100f : 0f, brightness.Available, false, GlimbarIcon.Sun,
			brightness.Available ? $"{brightness.Percent}%" : GlimbarLocalization.Translate("n/a"), opacity, pointer);
		SKRect volumeBounds = SKRect.Create(brightnessBounds.Right + gap, panel.Top, sliderWidth, sliderHeight);
		float volume = Math.Clamp(state.Volume.Level, 0f, 1f);
		bool muted = state.Volume.Muted;
		string volumeLabel = muted ? GlimbarLocalization.Translate("Muted") : $"{(int)MathF.Round(volume * 100f)}%";
		DrawSliderControl(canvas, volumeBounds, IslandHit.VolumeSlider, volume, true, muted, GlimbarIcon.Volume1,
			volumeLabel, opacity, pointer, _volumeGlyph);
		float gridLeft = volumeBounds.Right + gap;
		float chipsTop = panel.Top + gridHeight + gap;
		if (listOpen)
		{
			SKRect listBounds = new(gridLeft, panel.Top, panel.Right, chipsTop + chipsHeight);
			DrawControlListPanel(canvas, listBounds, state, content.ControlList, opacity * _controlListExpansion, pointer);
			return;
		}
		if (content.Picker.Kind != DevicePickerKind.None)
		{
			SKRect pickerBounds = new(gridLeft, panel.Top, panel.Right, panel.Top + gridHeight);
			DrawDevicePicker(canvas, pickerBounds, content.Picker, opacity);
		}
		else
		{
			TileGridLayout grid = new()
			{
				ContentBounds = panel,
				GridLeft = gridLeft,
				TileWidth = (panel.Right - gridLeft - 2f * gap) / 3f,
				TileHeight = 56f
			};
			IReadOnlyList<ControlTile> tiles = state.Tiles ?? ControlTileLayout.BuildTiles(state.WiFiAvailable,
				state.BluetoothAvailable, state.NightLightAvailable, state.FocusAssistAvailable, state.Power.HasBattery);
			for (int index = 0; index < tiles.Count; index++)
				DrawControlTile(canvas, GetControlTileBounds(index, ref grid), tiles[index], state, opacity, pointer);
		}
		SKRect chips = SKRect.Create(panel.Left, chipsTop, panel.Width, chipsHeight);
		DrawPowerPlanChips(canvas, chips, state, opacity * (1f - _controlListExpansion), pointer);
	}

	private void DrawControlTile(SKCanvas canvas, SKRect rect, ControlTile tile, ControlsState state, float opacity, SKPoint? pointer)
	{
		switch (tile)
		{
			case ControlTile.WiFi:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Wi-Fi"), FormatToggleState(state.WiFi, state.WiFiAvailable),
					state.WiFi ? GlimbarIcon.Wifi : GlimbarIcon.WifiOff, _connectivityBlue, state.WiFi, state.WiFiAvailable,
					IslandHit.WiFiToggle, opacity, pointer, ControlListKind.WiFi);
				break;
			case ControlTile.Bluetooth:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Bluetooth"), FormatToggleState(state.Bluetooth, state.BluetoothAvailable),
					GlimbarIcon.Bluetooth, _connectivityBlue, state.Bluetooth, state.BluetoothAvailable,
					IslandHit.BluetoothToggle, opacity, pointer, ControlListKind.Bluetooth);
				break;
			case ControlTile.NightLight:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Night light"), FormatToggleState(state.NightLight, state.NightLightAvailable),
					GlimbarIcon.Moon, IslandPaintColors.NightLightOrange, state.NightLight, state.NightLightAvailable, IslandHit.NightLightToggle,
					opacity, pointer, state.NightLightStrength.HasValue ? ControlListKind.NightLight : ControlListKind.None);
				break;
			case ControlTile.Focus:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Focus"), FormatToggleState(state.FocusAssist, state.FocusAssistAvailable),
					GlimbarIcon.BellOff, _focusPurple, state.FocusAssist, state.FocusAssistAvailable, IslandHit.FocusToggle, opacity, pointer);
				break;
			case ControlTile.Mute:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Mute"), GlimbarLocalization.Translate(state.Volume.Muted ? "Muted" : "Sound on"),
					state.Volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, _removeRed, state.Volume.Muted, true, IslandHit.MuteToggle, opacity, pointer,
					state.AppMixerEnabled ? ControlListKind.AppMixer : ControlListKind.None, _volumeGlyph);
				break;
			case ControlTile.Battery:
				DrawPowerStatus(canvas, rect, state, opacity);
				break;
			case ControlTile.Output:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Sound"),
					state.OutputName.Length > 0 ? state.OutputName : GlimbarLocalization.Translate("Choose"),
					GlimbarIcon.Headphones, _connectivityBlue, false, true, IslandHit.CallOutput, opacity, pointer);
				break;
			case ControlTile.Microphone:
			{
				string title = GlimbarLocalization.Translate("Mic");
				string status = !state.Mic.Available ? GlimbarLocalization.Translate("No mic")
					: state.Mic.Muted ? GlimbarLocalization.Translate("Muted") : GlimbarLocalization.Translate("On");
				DrawControlToggleTile(canvas, rect, title, status, state.Mic.Muted ? GlimbarIcon.MicOff : GlimbarIcon.Mic,
					_removeRed, state.Mic.Muted, state.Mic.Available, IslandHit.MicToggle, opacity, pointer);
				break;
			}
			case ControlTile.Input:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Mic input"),
					state.InputName.Length > 0 ? state.InputName : GlimbarLocalization.Translate("Choose"),
					GlimbarIcon.Mic, _connectivityBlue, false, true, IslandHit.CallInput, opacity, pointer);
				break;
		}
	}

	private void DrawSliderControl(SKCanvas canvas, SKRect rect, IslandHit hit, float value, bool isEnabled,
		bool isMuted, GlimbarIcon icon, string label, float opacity, SKPoint? pointer,
		VolumeGlyphTransition? volumeGlyph = null)
	{
		float hoverAlpha = isEnabled ? GetHitAlpha(hit, PressedHit.Kind == hit || IsPointInRect(pointer, rect)) : 0f;
		float enabledOpacity = isEnabled ? 1f : 0.35f;
		float trackRadius = ScaleByPanelFactor(18f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 8f * hoverAlpha) * opacity * enabledOpacity));
		DrawRoundRect(canvas, rect, trackRadius, _fillPaint);
		float fillTop = rect.Bottom - rect.Height * Math.Clamp(value, 0f, 1f);
		bool hasFill = value > 0.001f;
		if (hasFill)
		{
			canvas.Save();
			ClipRoundRect(canvas, rect, trackRadius);
			_fillPaint.Color = isMuted
				? GetContrastColor().WithAlpha((byte)(85f * opacity * enabledOpacity))
				: GetForegroundColor().WithAlpha((byte)(255f * opacity * enabledOpacity));
			canvas.DrawRect(new SKRect(rect.Left, fillTop, rect.Right, rect.Bottom), _fillPaint);
			canvas.Restore();
		}
		SKFont labelFont = label.EndsWith("%", StringComparison.Ordinal) ? _monoCaptionFont : _captionFont;
		bool splitColors = hasFill && !isMuted;
		canvas.Save();
		if (splitColors)
			canvas.ClipRect(new SKRect(rect.Left, rect.Top - 4f, rect.Right, fillTop));
		DrawSliderIconAndLabel(GetForegroundColor());
		canvas.Restore();
		if (splitColors)
		{
			canvas.Save();
			canvas.ClipRect(new SKRect(rect.Left, fillTop, rect.Right, rect.Bottom + 4f));
			DrawSliderIconAndLabel(GetInvertedForegroundColor());
			canvas.Restore();
		}
		if (isEnabled)
			RegisterHit(hit, rect);

		void DrawSliderIconAndLabel(SKColor color)
		{
			if (volumeGlyph != null)
				VolumeGlyphPainter.Draw(canvas, volumeGlyph, rect.MidX, rect.Bottom - 17f, 18f, color.WithAlpha((byte)(255f * opacity * enabledOpacity)));
			else
				IconPainter.DrawCenteredIcon(canvas, icon, rect.MidX, rect.Bottom - 17f, 18f, color.WithAlpha((byte)(255f * opacity * enabledOpacity)));
			_textPaint.Color = color.WithAlpha((byte)(240f * opacity * enabledOpacity));
			DrawText(canvas, label, rect.MidX, rect.Top + 19f, SKTextAlign.Center, labelFont, _textPaint);
		}
	}

	private void DrawControlToggleTile(SKCanvas canvas, SKRect rect, string title, string detail, GlimbarIcon icon,
		SKColor color, bool isOn, bool isEnabled, IslandHit hit, float opacity, SKPoint? pointer, ControlListKind kind = ControlListKind.None,
		VolumeGlyphTransition? volumeGlyph = null)
	{
		float hover = isEnabled ? GetHitAlpha(hit, IsPointInRect(pointer, rect)) : 0f;
		float press = isEnabled ? GetHitScale(hit, IsPressedHit(hit, pointer, rect)) : 0f;
		float enabledOpacity = isEnabled ? 1f : 0.35f;
		canvas.Save();
		float scale = 1f - 0.05f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		float tileRadius = ScaleByPanelFactor(16f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((18f + 10f * hover) * opacity * enabledOpacity));
		DrawRoundRect(canvas, rect, tileRadius, _fillPaint);
		if (isOn)
		{
			_fillPaint.Color = color.WithAlpha((byte)(48f * opacity * enabledOpacity));
			DrawRoundRect(canvas, rect, tileRadius, _fillPaint);
		}
		SKPoint center = new(rect.Left + 19f, rect.Top + 18f);
		_fillPaint.Color = isOn ? color.WithAlpha((byte)(255f * opacity * enabledOpacity))
			: GetContrastColor().WithAlpha((byte)(26f * opacity * enabledOpacity));
		canvas.DrawCircle(center, 11.5f, _fillPaint);
		SKColor iconColor = (isOn ? SKColors.White : GetForegroundColor()).WithAlpha((byte)(255f * opacity * enabledOpacity));
		if (volumeGlyph != null)
			VolumeGlyphPainter.Draw(canvas, volumeGlyph, center.X, center.Y, 13f, iconColor);
		else
			IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 13f, iconColor);
		float textWidth = rect.Width - 16f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity * enabledOpacity));
		DrawText(canvas, EllipsizeText(title, _captionFont, textWidth), rect.Left + 9f, rect.Bottom - 17f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(128, opacity * enabledOpacity);
		DrawText(canvas, EllipsizeText(detail, _captionFont, textWidth), rect.Left + 9f, rect.Bottom - 6f, SKTextAlign.Left, _captionFont, _textPaint);
		SKRect moreBounds = new(rect.Right - 34f, rect.Top, rect.Right, rect.Top + 36f);
		bool showMore = isEnabled && kind != ControlListKind.None;
		if (showMore)
		{
			float moreHover = GetHitAlpha(IslandHit.ControlMore, IsPointInRect(pointer, moreBounds), (int)kind);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(34f * moreHover * opacity));
			canvas.DrawCircle(rect.Right - 17f, center.Y, 10f, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronRight, rect.Right - 17f, center.Y, 13f,
				GetForegroundColor().WithAlpha((byte)((112f + 143f * moreHover) * opacity)));
		}
		canvas.Restore();
		if (isEnabled)
			RegisterHit(hit, rect);
		if (showMore)
			RegisterHit(IslandHit.ControlMore, moreBounds, (int)kind);
	}

	private static SKRect GetControlTileBounds(int index, ref TileGridLayout grid)
	{
		float left = grid.GridLeft + index % 3 * (grid.TileWidth + 8f);
		float top = grid.ContentBounds.Top + index / 3 * (grid.TileHeight + 8f);
		return SKRect.Create(left, top, grid.TileWidth, grid.TileHeight);
	}

	private static string FormatToggleState(bool isOn, bool isAvailable) =>
		GlimbarLocalization.Translate(!isAvailable ? "Not here" : isOn ? "On" : "Off");

	private void DrawHorizontalSlider(SKCanvas canvas, IslandHit hit, float left, float right, float centerY,
		float value, bool isEnabled, float opacity, bool dimmed = false, int index = 0)
	{
		float intensity = !isEnabled ? 0.35f : dimmed ? 0.45f : 1f;
		SKRect bounds = new(left, centerY - 2.5f, right, centerY + 2.5f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(51f * opacity * intensity));
		DrawRoundRect(canvas, bounds, 2.5f, _fillPaint);
		float thumbX = left + (right - left) * Math.Clamp(value, 0f, 1f);
		byte alpha = (byte)(255f * opacity * intensity);
		if (thumbX > left)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
			DrawRoundRect(canvas, new SKRect(left, bounds.Top, thumbX, bounds.Bottom), 2.5f, _fillPaint);
		}
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawCircle(thumbX, centerY, 9.5f, _fillPaint);
		_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
		canvas.DrawCircle(thumbX, centerY, 7f, _fillPaint);
		if (isEnabled)
			RegisterHit(hit, new SKRect(left - 7f, centerY - 14f, right + 7f, centerY + 14f), index);
	}

	private void DrawVolumeStatusIcon(SKCanvas canvas, float left, float y, bool muted, float level, float opacity)
	{
		GlimbarIcon icon = VolumeGlyphTransition.IsSilent(level, muted) ? GlimbarIcon.VolumeX
			: VolumeGlyphTransition.IsHigh(level, muted) ? GlimbarIcon.Volume : GlimbarIcon.Volume1;
		IconPainter.DrawCenteredIcon(canvas, icon, left + 7f, y, 18f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
	}

	private void DrawPowerStatus(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity)
	{
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(16f), _fillPaint);
		SKPoint iconCenter = new(bounds.Left + 19f, bounds.Top + 18f);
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
		string status = controls.Power.OnAc
			? (controls.Power.IsCharging ? GlimbarLocalization.Translate("Charging") : GlimbarLocalization.Translate("Plugged in"))
			: (controls.BatteryDetail.Length > 0 ? controls.BatteryDetail : GlimbarLocalization.Translate("On battery"));
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, EllipsizeText(status, _captionFont, bounds.Width - 16f), bounds.Left + 9f, bounds.Bottom - 6f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawPowerPlanChips(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity, SKPoint? pointer)
	{
		if (controls.Plans is { } plans)
		{
			var names = plans.Named.Select(plan => plan.Name);
			if (plans.More)
				names = names.Append(GlimbarLocalization.Translate("More"));
			DrawSegmentedControl(canvas, bounds, names.ToArray(), plans.Selected, IslandHit.PowerPlanChip, opacity, pointer);
			return;
		}
		if (controls.PowerMode.Length == 0)
			return;
		var modes = PowerModeService.ModeOptions;
		int selectedIndex = 0;
		string[] labels = new string[modes.Length];
		for (int index = 0; index < modes.Length; index++)
		{
			var (name, label) = modes[index];
			labels[index] = GlimbarLocalization.Translate(label);
			if (controls.PowerMode == name || (controls.PowerMode == "Better performance" && name == "Balanced"))
				selectedIndex = index;
		}
		DrawSegmentedControl(canvas, bounds, labels, selectedIndex, IslandHit.PowerModeChip, opacity, pointer);
	}

	private void DrawSegmentedControl(SKCanvas canvas, SKRect bounds, string[] labels, int selectedIndex, IslandHit hit, float opacity, SKPoint? pointer)
	{
		int optionCount = labels.Length;
		if (selectedIndex < 0)
			_selectedPowerPlanPosition = -1f;
		else if (_selectedPowerPlanPosition < 0f || _selectedPowerPlanPosition > (float)(optionCount - 1))
			_selectedPowerPlanPosition = selectedIndex;
		if (selectedIndex >= 0)
		{
			_selectedPowerPlanPosition = EaseValueTowardsTarget(_selectedPowerPlanPosition, selectedIndex, 14f, _frameDeltaSeconds);
			if (IsAnimationPending(_selectedPowerPlanPosition, selectedIndex))
				RequestRedraw();
			else
				_selectedPowerPlanPosition = selectedIndex;
		}
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(16f * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(13f), _fillPaint);
		float optionWidth = bounds.Width / (float)optionCount;
		if (selectedIndex >= 0)
		{
			SKRect rect = SKRect.Create(bounds.Left + _selectedPowerPlanPosition * optionWidth + 3f, bounds.Top + 3f, optionWidth - 6f, bounds.Height - 6f);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(10f), _fillPaint);
		}
		for (int index = 0; index < optionCount; index++)
		{
			SKRect optionBounds = SKRect.Create(bounds.Left + (float)index * optionWidth, bounds.Top, optionWidth, bounds.Height);
			bool selected = selectedIndex >= 0 && MathF.Abs((float)index - _selectedPowerPlanPosition) < 0.5f;
			if (!selected)
				DrawHoverHighlight(canvas, SKRect.Inflate(optionBounds, -3f, -3f), 10f, GetHitAlpha(hit, IsPointInRect(pointer, optionBounds), index) * 0.6f, opacity);
			_textPaint.Color = (selected ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((float)(selected ? 255 : 176) * opacity));
			DrawText(canvas, EllipsizeText(labels[index], _captionFont, optionBounds.Width - 14f), optionBounds.MidX, optionBounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
			RegisterHit(hit, optionBounds, index);
		}
	}

	internal static SKColor GetBatteryColor(int percent, bool charging)
	{
		if (!charging && percent <= 50)
			return percent <= 20 ? new SKColor(byte.MaxValue, 69, 58) : _batteryMediumYellow;
		return new SKColor(48, 209, 88);
	}

	internal void DrawAudioDeviceRow(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, string deviceName, float level, SKColor color, IslandHit deviceHit, IslandHit testHit, string testLabel, bool testing, float opacity, SKPoint? pointer)
	{
		float rowRadius = ScaleByPanelFactor(9f);
		float testWidth = MeasureTextWidth(_captionFont, testLabel) + 18f;
		SKRect testButton = SKRect.Create(bounds.Right - testWidth - 4f, bounds.Top + 4f, testWidth, bounds.Height - 8f);
		float deviceHover = GetHitAlpha(deviceHit, IsPointInRect(pointer, bounds) && !IsPointInRect(pointer, testButton));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((16f + 10f * deviceHover) * opacity));
		DrawRoundRect(canvas, bounds, rowRadius, _fillPaint);
		float meterFraction = MathF.Sqrt(Math.Clamp(level, 0f, 1f));
		if (meterFraction > 0.01f)
		{
			canvas.Save();
			ClipRoundRect(canvas, bounds, rowRadius);
			_fillPaint.Color = color.WithAlpha((byte)(42f * opacity));
			canvas.DrawRect(new SKRect(bounds.Left, bounds.Top, bounds.Left + bounds.Width * meterFraction, bounds.Bottom), _fillPaint);
			_fillPaint.Color = color.WithAlpha((byte)(224f * opacity));
			canvas.DrawRect(new SKRect(bounds.Left, bounds.Bottom - 2f, bounds.Left + bounds.Width * meterFraction, bounds.Bottom), _fillPaint);
			canvas.Restore();
		}
		RegisterHit(deviceHit, bounds);
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.Left + 14f, bounds.MidY, 13f, GetForegroundColor().WithAlpha((byte)(200f * opacity)));
		float labelWidth = testButton.Left - 22f - (bounds.Left + 27f);
		string deviceLabel = EllipsizeText(deviceName, _captionFont, labelWidth);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(236f * opacity));
		DrawText(canvas, deviceLabel, bounds.Left + 27f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronDown, bounds.Left + 27f + MeasureTextWidth(_captionFont, deviceLabel) + 9f, bounds.MidY + 0.5f, 10f, GetForegroundColor().WithAlpha((byte)((112f + 80f * deviceHover) * opacity)));
		float testHover = GetHitAlpha(testHit, IsPointInRect(pointer, testButton));
		_fillPaint.Color = testing ? color.WithAlpha((byte)(230f * opacity)) : GetContrastColor().WithAlpha((byte)((20f + 20f * testHover) * opacity));
		DrawRoundRect(canvas, testButton, ScaleByPanelFactor(testButton.Height / 2f), _fillPaint);
		_textPaint.Color = (testing ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)(240f * opacity));
		DrawText(canvas, testLabel, testButton.MidX, testButton.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(testHit, testButton);
	}

	private static void DrawCheckGlyph(SKCanvas canvas, float centerX, float centerY, SKColor color) =>
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, centerX, centerY, 13f, color);

	internal void DrawDevicePicker(SKCanvas canvas, SKRect bounds, DevicePickerState picker, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, picker.Kind == DevicePickerKind.Output ? GlimbarLocalization.Translate("Play sound on") : GlimbarLocalization.Translate("Record from"), bounds.Left, bounds.Top + 14f, SKTextAlign.Left, _captionFont, _textPaint);
		string doneLabel = GlimbarLocalization.Translate("Done");
		float doneWidth = MeasureTextWidth(_captionFont, doneLabel);
		_textPaint.Color = GetAccentColor().WithAlpha(alpha);
		DrawText(canvas, doneLabel, bounds.Right, bounds.Top + 14f, SKTextAlign.Right, _captionFont, _textPaint);
		RegisterHit(IslandHit.DevicePickerClose, SKRect.Create(bounds.Right - doneWidth - 8f, bounds.Top, doneWidth + 12f, 20f));
		float rowsTop = bounds.Top + 24f;
		int rowsPerColumn = Math.Max(1, (int)((bounds.Bottom - rowsTop) / 22f));
		if (picker.Devices.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(255, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("No devices found."), bounds.Left, rowsTop + 15f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		int columnCount = picker.Devices.Count <= rowsPerColumn ? 1 : 2;
		List<int> visibleIndices = Enumerable.Range(0, Math.Min(picker.Devices.Count, rowsPerColumn * columnCount)).ToList();
		int defaultIndex = picker.Devices.ToList().FindIndex(candidate => candidate.IsDefault);
		if (defaultIndex >= 0 && !visibleIndices.Contains(defaultIndex))
			visibleIndices[visibleIndices.Count - 1] = defaultIndex;
		float columnWidth = (bounds.Width - (float)(columnCount - 1) * 6f) / (float)columnCount;
		for (int slot = 0; slot < visibleIndices.Count; slot++)
		{
			int deviceIndex = visibleIndices[slot];
			AudioOutput device = picker.Devices[deviceIndex];
			SKRect deviceBounds = SKRect.Create(bounds.Left + (float)(slot / rowsPerColumn) * (columnWidth + 6f), rowsTop + (float)(slot % rowsPerColumn) * 22f, columnWidth, 20f);
			_fillPaint.Color = _translucentWhite.WithAlpha((byte)((float)(device.IsDefault ? 46 : 20) * opacity));
			DrawRoundRect(canvas, deviceBounds, ScaleByPanelFactor(8f), _fillPaint);
			if (device.IsDefault)
				DrawCheckGlyph(canvas, deviceBounds.Left + 11f, deviceBounds.MidY, GetAccentColor().WithAlpha(alpha));
			_textPaint.Color = device.IsDefault ? GetForegroundColor().WithAlpha(alpha) : GetMutedTextColor(255, opacity);
			string label = device.Full.Length > 0 ? device.Full : device.Name;
			DrawText(canvas, EllipsizeText(label, _captionFont, deviceBounds.Width - 30f), deviceBounds.Left + 22f, deviceBounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			RegisterHit(IslandHit.DevicePick, deviceBounds, deviceIndex);
		}
	}

	private void DrawControlListPanel(SKCanvas canvas, SKRect bounds, ControlsState controls, ControlListState list, float opacity, SKPoint? pointer)
	{
		if (_lastControlListKind != list.Kind)
		{
			_lastControlListKind = list.Kind;
			_controlListOffset = float.NaN;
		}
		DrawControlListHeader(canvas, bounds, list, opacity, pointer);
		SKRect body = new(bounds.Left, bounds.Top + 24f, bounds.Right, bounds.Bottom);
		if (list.Kind == ControlListKind.NightLight)
		{
			DrawNightLightPanel(canvas, body, controls, opacity, pointer);
			return;
		}
		if (list.Message.Length > 0)
			body.Top = DrawControlListMessage(canvas, body, list.Message, opacity);
		if (list.Rows.Count > 0)
			DrawControlListRows(canvas, body, list, opacity, pointer);
		else
			ControlListScrollMetrics = default;
	}

	private void DrawControlListHeader(SKCanvas canvas, SKRect bounds, ControlListState list, float opacity, SKPoint? pointer)
	{
		float linksLeft = DrawControlListLink(canvas, GlimbarLocalization.Translate("Done"), bounds.Right, bounds.Top, IslandHit.ControlListClose, GetAccentColor(), opacity, pointer);
		if (list.Link.Length > 0)
			linksLeft = DrawControlListLink(canvas, list.Link, linksLeft - 14f, bounds.Top, IslandHit.ControlListLink, GetForegroundColor(), opacity, pointer);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		string title = EllipsizeText(list.Title, _captionFont, linksLeft - 10f - bounds.Left);
		DrawText(canvas, title, bounds.Left, bounds.Top + 14f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private float DrawControlListLink(SKCanvas canvas, string label, float right, float top, IslandHit hit, SKColor color, float opacity, SKPoint? pointer)
	{
		float left = right - MeasureTextWidth(_captionFont, label);
		SKRect hitBounds = new(left - 6f, top - 2f, right + 6f, top + 21f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, hitBounds));
		float alpha = color == GetForegroundColor() ? 153f + 86f * hover : 208f + 47f * hover;
		_textPaint.Color = color.WithAlpha((byte)(alpha * opacity));
		DrawText(canvas, label, right, top + 14f, SKTextAlign.Right, _captionFont, _textPaint);
		RegisterHit(hit, hitBounds);
		return left;
	}

	private float DrawControlListMessage(SKCanvas canvas, SKRect bounds, string message, float opacity)
	{
		_textPaint.Color = GetMutedTextColor(192, opacity);
		float baseline = bounds.Top + 16f;
		foreach (string line in WrapTextLines(message, _captionFont, bounds.Width - 8f, 4))
		{
			DrawText(canvas, line, bounds.Left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			baseline += 16f;
		}
		return baseline - 6f;
	}

	private void DrawControlListRows(SKCanvas canvas, SKRect viewport, ControlListState list, float opacity, SKPoint? pointer)
	{
		float rowHeight = list.Kind switch { ControlListKind.AppMixer => 32f, ControlListKind.Bluetooth => 44f, _ => 26f };
		const float gap = 2f;
		float stride = rowHeight + gap;
		float contentHeight = list.Rows.Count * stride - gap;
		ControlListScrollMetrics = (Content: contentHeight, Viewport: viewport.Height);
		float targetOffset = ScrollGeometry.ClampOffset(list.Scroll, contentHeight, viewport.Height);
		if (float.IsNaN(_controlListOffset) || ReduceMotion || PressedHit.Kind == IslandHit.ControlListRow)
			_controlListOffset = targetOffset;
		_controlListOffset = EaseValueTowardsTarget(_controlListOffset, targetOffset, 22f, _frameDeltaSeconds);
		if (MathF.Abs(_controlListOffset - targetOffset) > 0.2f)
			RequestRedraw();
		else
			_controlListOffset = targetOffset;
		bool canScroll = ScrollGeometry.CanScroll(contentHeight, viewport.Height);
		float rowWidth = viewport.Width - (canScroll ? 9f : 0f);
		SKRect rowsBounds = new(viewport.Left, viewport.Top, viewport.Left + rowWidth, viewport.Bottom);
		canvas.Save();
		ClipRoundRect(canvas, rowsBounds, ScaleByPanelFactor(8f));
		for (int index = 0; index < list.Rows.Count; index++)
		{
			float top = viewport.Top + index * stride - _controlListOffset;
			SKRect rowBounds = SKRect.Create(viewport.Left, top, rowWidth, rowHeight);
			if (rowBounds.Bottom <= viewport.Top || rowBounds.Top >= viewport.Bottom)
				continue;
			SKRect visible = SKRect.Intersect(rowBounds, viewport);
			if (list.Rows[index].Audio is { } audio)
			{
				int first = HitRegionCount;
				RegisterHit(IslandHit.ControlListRow, visible, index);
				DrawAppMixerRow(canvas, rowBounds, audio, pointer, opacity);
				ClipHitRegions(first, visible);
				continue;
			}
			bool enabled = list.Kind != ControlListKind.Bluetooth || !list.Rows[index].Busy;
			DrawControlListRow(canvas, rowBounds, list, index, enabled && IsPointInRect(pointer, visible), opacity);
			if (enabled) RegisterHit(IslandHit.ControlListRow, visible, index);
		}
		canvas.Restore();
		if (canScroll)
		{
			ScrollThumb thumb = ScrollGeometry.GetThumb(_controlListOffset, contentHeight, viewport.Height, viewport.Height, 18f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(80f * opacity));
			canvas.DrawRoundRect(SKRect.Create(viewport.Right - 3f, viewport.Top + thumb.Start, 3f, thumb.Length), 1.5f, 1.5f, _fillPaint);
		}
	}

	private void DrawAppMixerRow(SKCanvas canvas, SKRect bounds, AppVolume app, SKPoint? pointer, float opacity)
	{
		var mute = SKRect.Create(bounds.Left, bounds.Top, 30f, bounds.Height);
		float hover = GetHitAlpha(IslandHit.AppMute, IsPointInRect(pointer, mute), app.Id);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(9f), _fillPaint);
		DrawHoverHighlight(canvas, SKRect.Inflate(mute, -2f, -2f), 8f, hover, opacity);
		var volume = app.Volume;
		IconPainter.DrawCenteredIcon(canvas, volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume,
			mute.MidX, mute.MidY, 15f, (volume.Muted ? _removeRed : GetForegroundColor()).WithAlpha((byte)(240f * opacity)));
		RegisterHit(IslandHit.AppMute, mute, app.Id);

		float left = bounds.Left + bounds.Width * 0.48f;
		float right = bounds.Right - MeasureTextWidth(_monoCaptionFont, "100%") - 21f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(app.Name, _captionFont, left - mute.Right - 12f), mute.Right,
			bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		DrawText(canvas, $"{HudPainter.LevelPercent(volume.Level)}%", bounds.Right - 8f,
			bounds.MidY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		DrawHorizontalSlider(canvas, IslandHit.AppVolumeSlider, left, right, bounds.MidY,
			volume.Level, true, opacity, volume.Muted, app.Id);
	}

	private void DrawControlListRow(SKCanvas canvas, SKRect bounds, ControlListState list, int index, bool hovered, float opacity)
	{
		ControlListRow row = list.Rows[index];
		float hover = GetHitAlpha(IslandHit.ControlListRow, hovered, index);
		_fillPaint.Color = _translucentWhite.WithAlpha((byte)(((row.Active ? 46f : 20f) + 18f * hover) * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(8f), _fillPaint);
		SKColor titleColor = GetForegroundColor().WithAlpha((byte)((row.Active ? 255f : 208f) * opacity));
		SKColor iconColor = row.Active ? GetAccentColor().WithAlpha((byte)(255f * opacity)) : titleColor;
		IconPainter.DrawCenteredIcon(canvas, GetControlRowIcon(list.Kind, row), bounds.Left + 14f, bounds.MidY, 14f, iconColor);
		if (list.Kind == ControlListKind.Bluetooth && row.Detail.Length > 0)
		{
			DrawBluetoothDevice(canvas, bounds, row, titleColor, hover, opacity);
			return;
		}
		float textRight = bounds.Right - 9f;
		if (row.Locked)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Lock, textRight - 5f, bounds.MidY, 11f, GetMutedTextColor(144, opacity));
			textRight -= 17f;
		}
		bool showHover = hover > 0.5f && row.Hover.Length > 0 && !row.Busy;
		string detail = showHover ? row.Hover : row.Detail;
		if (detail.Length > 0)
		{
			detail = EllipsizeText(detail, _captionFont, bounds.Width * 0.45f);
			_textPaint.Color = showHover ? GetForegroundColor().WithAlpha((byte)(240f * opacity)) : GetMutedTextColor(160, opacity);
			DrawText(canvas, detail, textRight, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
			textRight -= MeasureTextWidth(_captionFont, detail) + 8f;
		}
		float textLeft = bounds.Left + 27f;
		_textPaint.Color = titleColor;
		DrawText(canvas, EllipsizeText(row.Title, _captionFont, textRight - textLeft), textLeft, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawBluetoothDevice(SKCanvas canvas, SKRect bounds, ControlListRow row, SKColor title, float hover, float opacity)
	{
		float left = bounds.Left + 28f;
		float right = bounds.Right - 7f;
		if (!row.Busy)
		{
			string action = row.Hover;
			if (row.OpensSettings && MeasureTextWidth(_captionFont, action) > bounds.Width * 0.35f)
				action = GlimbarLocalization.Translate("Settings");
			float width = MeasureTextWidth(_captionFont, action) + (row.OpensSettings ? 30f : 18f);
			SKRect button = SKRect.Create(right - width, bounds.MidY - 12f, width, 24f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)((24f + hover * 22f) * opacity));
			DrawRoundRect(canvas, button, ScaleByPanelFactor(9f), _fillPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
			DrawText(canvas, action, button.Left + 9f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			if (row.OpensSettings)
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ExternalLink, right - 12f, bounds.MidY, 10f, _textPaint.Color);
			right = button.Left - 6f;
		}
		_textPaint.Color = title;
		DrawText(canvas, EllipsizeText(row.Title, _captionFont, right - left), left, bounds.MidY - 3f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(195, opacity);
		DrawText(canvas, EllipsizeText(row.Detail, _captionFont, right - left), left, bounds.MidY + 12f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private static GlimbarIcon GetControlRowIcon(ControlListKind kind, ControlListRow row) => kind switch
	{
		ControlListKind.WiFi => row.Bars switch
		{
			0 => GlimbarIcon.WifiOff,
			1 => GlimbarIcon.WifiLow,
			2 => GlimbarIcon.WifiHigh,
			_ => GlimbarIcon.Wifi,
		},
		ControlListKind.PowerPlans => row.Active ? GlimbarIcon.Check : GlimbarIcon.Zap,
		_ => BatteryWidgetPainter.GetBatteryDeviceIcon(row.Device),
	};

	private void DrawNightLightPanel(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity, SKPoint? pointer)
	{
		SKRect slider = SKRect.Create(bounds.Left, bounds.Top + 2f, bounds.Width, 54f);
		int strength = controls.NightLightStrength.GetValueOrDefault();
		float fraction = Math.Clamp(strength / 100f, 0f, 1f);
		float hover = GetHitAlpha(IslandHit.NightLightStrength, PressedHit.Kind == IslandHit.NightLightStrength || IsPointInRect(pointer, slider));
		float trackRadius = ScaleByPanelFactor(16f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 8f * hover) * opacity));
		DrawRoundRect(canvas, slider, trackRadius, _fillPaint);
		float fillRight = slider.Left + slider.Width * fraction;
		SKRect filled = new(slider.Left, slider.Top, fillRight, slider.Bottom);
		SKRect unfilled = new(fillRight, slider.Top, slider.Right, slider.Bottom);
		canvas.Save();
		ClipRoundRect(canvas, slider, trackRadius);
		_fillPaint.Color = IslandPaintColors.NightLightOrange.WithAlpha((byte)(255f * opacity * (controls.NightLight ? 1f : 0.45f)));
		if (fraction > 0.001f)
			canvas.DrawRect(filled, _fillPaint);
		canvas.Restore();
		string percentage = $"{strength}%";
		DrawNightLightStrengthLabel(unfilled, GetForegroundColor());
		DrawNightLightStrengthLabel(filled, controls.NightLight ? new SKColor(28, 18, 0) : GetForegroundColor());
		RegisterHit(IslandHit.NightLightStrength, slider);
		SKRect toggle = SKRect.Create(bounds.Left, slider.Bottom + 8f, bounds.Width, 40f);
		DrawToggleRow(canvas, toggle, GlimbarLocalization.Translate("Night light"), GlimbarIcon.Moon, IslandPaintColors.NightLightOrange, controls.NightLight, IslandHit.NightLightToggle, opacity, pointer);

		void DrawNightLightStrengthLabel(SKRect clip, SKColor color)
		{
			canvas.Save();
			canvas.ClipRect(clip);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Moon, slider.Left + 22f, slider.MidY, 17f, color.WithAlpha((byte)(255f * opacity)));
			_textPaint.Color = color.WithAlpha((byte)(240f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Strength"), slider.Left + 40f, slider.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			DrawText(canvas, percentage, slider.Right - 16f, slider.MidY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			canvas.Restore();
		}
	}

	private void DrawToggleRow(SKCanvas canvas, SKRect bounds, string title, GlimbarIcon icon, SKColor color,
		bool isOn, IslandHit hit, float opacity, SKPoint? pointer)
	{
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, bounds));
		float radius = ScaleByPanelFactor(14f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 12f * hover) * opacity));
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		if (isOn)
		{
			_fillPaint.Color = color.WithAlpha((byte)(60f * opacity));
			DrawRoundRect(canvas, bounds, radius, _fillPaint);
		}
		SKPoint center = new(bounds.Left + 22f, bounds.MidY);
		_fillPaint.Color = isOn ? color.WithAlpha((byte)(255f * opacity)) : GetContrastColor().WithAlpha((byte)(28f * opacity));
		canvas.DrawCircle(center, 12f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 14f, (isOn ? SKColors.White : GetForegroundColor()).WithAlpha((byte)(255f * opacity)));
		string status = GlimbarLocalization.Translate(isOn ? "On" : "Off");
		_textPaint.Color = GetMutedTextColor(160, opacity);
		DrawText(canvas, status, bounds.Right - 14f, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		float titleLeft = bounds.Left + 42f;
		float titleWidth = bounds.Right - 22f - MeasureTextWidth(_captionFont, status) - titleLeft;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(title, _captionFont, titleWidth), titleLeft, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		RegisterHit(hit, bounds);
	}
}
