using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawAudioDeviceRow(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, string deviceName, float level, SKColor color, IslandHit deviceHit, IslandHit testHit, string testLabel, bool testing, float opacity, SKPoint? pointer)
	{
		SKRoundRect row = new SKRoundRect(bounds, ScaleByPanelFactor(9f));
		float testWidth = MeasureTextWidth(_captionFont, testLabel) + 18f;
		SKRect testButton = SKRect.Create(bounds.Right - testWidth - 4f, bounds.Top + 4f, testWidth, bounds.Height - 8f);
		float deviceHover = GetHitAlpha(deviceHit, IsPointInRect(pointer, bounds) && !IsPointInRect(pointer, testButton));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((16f + 10f * deviceHover) * opacity));
		canvas.DrawRoundRect(row, _fillPaint);
		float meterFraction = MathF.Sqrt(Math.Clamp(level, 0f, 1f));
		if (meterFraction > 0.01f)
		{
			canvas.Save();
			canvas.ClipRoundRect(row, SKClipOperation.Intersect, antialias: true);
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
		_fillPaint.Color = (testing ? color.WithAlpha((byte)(230f * opacity)) : GetContrastColor().WithAlpha((byte)((20f + 20f * testHover) * opacity)));
		canvas.DrawRoundRect(new SKRoundRect(testButton, ScaleByPanelFactor(testButton.Height / 2f)), _fillPaint);
		_textPaint.Color = (testing ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)(240f * opacity));
		DrawText(canvas, testLabel, testButton.MidX, testButton.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(testHit, testButton);
	}

	private static void DrawCheckGlyph(SKCanvas canvas, float centerX, float centerY, SKColor color)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, centerX, centerY, 13f, color);
	}

	private void DrawDevicePicker(SKCanvas canvas, SKRect bounds, DevicePickerState picker, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, (picker.Kind == DevicePickerKind.Output) ? GlimbarLocalization.Translate("Play sound on") : GlimbarLocalization.Translate("Record from"), bounds.Left, bounds.Top + 14f, SKTextAlign.Left, _captionFont, _textPaint);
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
		int columnCount = ((picker.Devices.Count <= rowsPerColumn) ? 1 : 2);
		List<int> visibleIndices = Enumerable.Range(0, Math.Min(picker.Devices.Count, rowsPerColumn * columnCount)).ToList();
		int defaultIndex = picker.Devices.ToList().FindIndex(candidate => candidate.IsDefault);
		if (defaultIndex >= 0 && !visibleIndices.Contains(defaultIndex))
		{
			visibleIndices[visibleIndices.Count - 1] = defaultIndex;
		}
		float columnWidth = (bounds.Width - (float)(columnCount - 1) * 6f) / (float)columnCount;
		for (int slot = 0; slot < visibleIndices.Count; slot++)
		{
			int deviceIndex = visibleIndices[slot];
			AudioOutput device = picker.Devices[deviceIndex];
			SKRect deviceBounds = SKRect.Create(bounds.Left + (float)(slot / rowsPerColumn) * (columnWidth + 6f), rowsTop + (float)(slot % rowsPerColumn) * 22f, columnWidth, 20f);
			_fillPaint.Color = TranslucentWhite.WithAlpha((byte)((float)(device.IsDefault ? 46 : 20) * opacity));
			canvas.DrawRoundRect(new SKRoundRect(deviceBounds, ScaleByPanelFactor(8f)), _fillPaint);
			if (device.IsDefault)
			{
				DrawCheckGlyph(canvas, deviceBounds.Left + 11f, deviceBounds.MidY, GetAccentColor().WithAlpha(alpha));
			}
			_textPaint.Color = (device.IsDefault ? GetForegroundColor().WithAlpha(alpha) : GetMutedTextColor(255, opacity));
			string label = ((device.Full.Length > 0) ? device.Full : device.Name);
			DrawText(canvas, EllipsizeText(label, _captionFont, deviceBounds.Width - 30f), deviceBounds.Left + 22f, deviceBounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			RegisterHit(IslandHit.DevicePick, deviceBounds, deviceIndex);
		}
	}
}
