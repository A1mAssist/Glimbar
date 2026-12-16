using System;
using System.Collections.Generic;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawControlsPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		const float sliderWidth = 56f;
		const float gridHeight = 120f;
		const float gap = 8f;
		const float chipsHeight = 32f;
		SKRect panel = new(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		ControlsState state = content.Controls;
		SKPoint? pointer = GetPanelPointer();
		bool listOpen = content.ControlList.Kind != ControlListKind.None;
		float target = listOpen ? 1f : 0f;
		_controlListExpansion = ReduceMotion || _renderingWidget
			? target
			: EaseValueTowardsTarget(_controlListExpansion, target, 16f, _frameDeltaSeconds);
		if (IsAnimationPending(_controlListExpansion, target))
		{
			NeedsRedraw = true;
		}
		else
		{
			_controlListExpansion = target;
		}

		float sliderHeight = gridHeight + (gap + chipsHeight) * _controlListExpansion;
		SKRect brightnessBounds = SKRect.Create(panel.Left, panel.Top, sliderWidth, sliderHeight);
		var brightness = state.Brightness;
		DrawSliderControl(canvas, brightnessBounds, IslandHit.BrightnessSlider,
			brightness.Available ? brightness.Percent / 100f : 0f, brightness.Available, false, GlimbarIcon.Sun,
			brightness.Available ? $"{brightness.Percent}%" : GlimbarLocalization.Translate("n/a"), opacity, pointer);

		SKRect volumeBounds = SKRect.Create(brightnessBounds.Right + gap, panel.Top, sliderWidth, sliderHeight);
		float volume = Math.Clamp(state.Volume.Level, 0f, 1f);
		bool muted = state.Volume.Muted;
		GlimbarIcon volumeIcon = muted || volume <= 0.01f ? GlimbarIcon.VolumeX
			: volume > 0.5f ? GlimbarIcon.Volume : GlimbarIcon.Volume1;
		string volumeLabel = muted ? GlimbarLocalization.Translate("Muted") : $"{(int)MathF.Round(volume * 100f)}%";
		DrawSliderControl(canvas, volumeBounds, IslandHit.VolumeSlider, volume, true, muted, volumeIcon, volumeLabel, opacity, pointer);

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
			{
				DrawControlTile(canvas, GetControlTileBounds(index, ref grid), tiles[index], state, opacity, pointer);
			}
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
					GlimbarIcon.Moon, _nightLightOrange, state.NightLight, state.NightLightAvailable, IslandHit.NightLightToggle,
					opacity, pointer, state.NightLightStrength.HasValue ? ControlListKind.NightLight : ControlListKind.None);
				break;
			case ControlTile.Focus:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Focus"), FormatToggleState(state.FocusAssist, state.FocusAssistAvailable),
					GlimbarIcon.BellOff, _focusPurple, state.FocusAssist, state.FocusAssistAvailable, IslandHit.FocusToggle, opacity, pointer);
				break;
			case ControlTile.Mute:
				DrawControlToggleTile(canvas, rect, GlimbarLocalization.Translate("Mute"), GlimbarLocalization.Translate(state.Volume.Muted ? "Muted" : "Sound on"),
					state.Volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, _removeRed, state.Volume.Muted, true, IslandHit.MuteToggle, opacity, pointer);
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
		bool isMuted, GlimbarIcon icon, string label, float opacity, SKPoint? pointer)
	{
		float hoverAlpha = isEnabled ? GetHitAlpha(hit, PressedHit.Kind == hit || IsPointInRect(pointer, rect)) : 0f;
		float enabledOpacity = isEnabled ? 1f : 0.35f;
		using SKRoundRect track = new(rect, ScaleByPanelFactor(18f));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 8f * hoverAlpha) * opacity * enabledOpacity));
		canvas.DrawRoundRect(track, _fillPaint);

		float fillTop = rect.Bottom - rect.Height * Math.Clamp(value, 0f, 1f);
		bool hasFill = value > 0.001f;
		if (hasFill)
		{
			canvas.Save();
			canvas.ClipRoundRect(track, SKClipOperation.Intersect, antialias: true);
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
		{
			canvas.ClipRect(new SKRect(rect.Left, rect.Top - 4f, rect.Right, fillTop));
		}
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
		{
			RegisterHit(hit, rect);
		}

		void DrawSliderIconAndLabel(SKColor color)
		{
			IconPainter.DrawCenteredIcon(canvas, icon, rect.MidX, rect.Bottom - 17f, 18f,
				color.WithAlpha((byte)(255f * opacity * enabledOpacity)));
			_textPaint.Color = color.WithAlpha((byte)(240f * opacity * enabledOpacity));
			DrawText(canvas, label, rect.MidX, rect.Top + 19f, SKTextAlign.Center, labelFont, _textPaint);
		}
	}

	private void DrawControlToggleTile(SKCanvas canvas, SKRect rect, string title, string detail, GlimbarIcon icon,
		SKColor color, bool isOn, bool isEnabled, IslandHit hit, float opacity, SKPoint? pointer, ControlListKind kind = ControlListKind.None)
	{
		float hover = isEnabled ? GetHitAlpha(hit, IsPointInRect(pointer, rect)) : 0f;
		float press = isEnabled ? GetHitScale(hit, IsPressedHit(hit, pointer, rect)) : 0f;
		float enabledOpacity = isEnabled ? 1f : 0.35f;
		canvas.Save();
		float scale = 1f - 0.05f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		using SKRoundRect tile = new(rect, ScaleByPanelFactor(16f));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((18f + 10f * hover) * opacity * enabledOpacity));
		canvas.DrawRoundRect(tile, _fillPaint);
		if (isOn)
		{
			_fillPaint.Color = color.WithAlpha((byte)(48f * opacity * enabledOpacity));
			canvas.DrawRoundRect(tile, _fillPaint);
		}

		SKPoint center = new(rect.Left + 19f, rect.Top + 18f);
		_fillPaint.Color = isOn ? color.WithAlpha((byte)(255f * opacity * enabledOpacity))
			: GetContrastColor().WithAlpha((byte)(26f * opacity * enabledOpacity));
		canvas.DrawCircle(center, 11.5f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 13f,
			(isOn ? SKColors.White : GetForegroundColor()).WithAlpha((byte)(255f * opacity * enabledOpacity)));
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
		if (isEnabled) RegisterHit(hit, rect);
		if (showMore) RegisterHit(IslandHit.ControlMore, moreBounds, (int)kind);
	}

	internal static SKRect GetControlTileBounds(int index, ref TileGridLayout grid)
	{
		float left = grid.GridLeft + (index % 3) * (grid.TileWidth + 8f);
		float top = grid.ContentBounds.Top + (index / 3) * (grid.TileHeight + 8f);
		return SKRect.Create(left, top, grid.TileWidth, grid.TileHeight);
	}

	internal static string FormatToggleState(bool isOn, bool isAvailable) =>
		GlimbarLocalization.Translate(!isAvailable ? "Not here" : isOn ? "On" : "Off");

	private void DrawHorizontalSlider(SKCanvas canvas, IslandHit hit, float left, float right, float centerY,
		float value, bool isEnabled, float opacity, bool dimmed = false)
	{
		float intensity = !isEnabled ? 0.35f : dimmed ? 0.45f : 1f;
		SKRect bounds = new(left, centerY - 2.5f, right, centerY + 2.5f);
		_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity * intensity));
		using SKRoundRect track = new(bounds, 2.5f);
		canvas.DrawRoundRect(track, _fillPaint);
		float thumbX = left + (right - left) * Math.Clamp(value, 0f, 1f);
		byte alpha = (byte)(255f * opacity * intensity);
		if (thumbX > left)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
			using SKRoundRect fill = new(new SKRect(left, bounds.Top, thumbX, bounds.Bottom), 2.5f);
			canvas.DrawRoundRect(fill, _fillPaint);
		}
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawCircle(thumbX, centerY, 9.5f, _fillPaint);
		_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
		canvas.DrawCircle(thumbX, centerY, 7f, _fillPaint);
		if (isEnabled)
		{
			RegisterHit(hit, new SKRect(left - 7f, centerY - 14f, right + 7f, centerY + 14f));
		}
	}

	private void DrawSunIcon(SKCanvas canvas, float x, float y, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Sun, x, y, 18f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
	}

	private void DrawVolumeStatusIcon(SKCanvas canvas, float left, float y, bool muted, float level, float opacity)
	{
		GlimbarIcon icon = muted ? GlimbarIcon.VolumeX : level > 0.66f ? GlimbarIcon.Volume
			: level > 0.01f ? GlimbarIcon.Volume1 : GlimbarIcon.VolumeX;
		IconPainter.DrawCenteredIcon(canvas, icon, left + 7f, y, 18f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
	}
}
