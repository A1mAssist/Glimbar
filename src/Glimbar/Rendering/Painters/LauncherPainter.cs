using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class LauncherPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private SKPathEffect? _launchSlotDashEffect;
	private SKMaskFilter? _launchSlotGlowFilter;
	private SKPaint? _launchSlotGlowPaint;

	internal void DrawPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKRect body = new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		LauncherState launcherState = content.Launcher;
		SKPoint? pointer = GetPanelPointer();
		float actionWidth = (body.Width - 16f) / 3f;
		DrawCaptureActionButton(canvas, SKRect.Create(body.Left, body.Top, actionWidth, 36f), GlimbarIcon.Camera, GlimbarLocalization.Translate("Screenshot"), IslandHit.Screenshot, true, false, opacity, pointer);
		DrawCaptureActionButton(canvas, SKRect.Create(body.Left + actionWidth + 8f, body.Top, actionWidth, 36f), GlimbarIcon.Scissors, GlimbarLocalization.Translate("Snip"), IslandHit.Snip, true, false, opacity, pointer);
		DrawCaptureActionButton(canvas, SKRect.Create(body.Left + (actionWidth + 8f) * 2f, body.Top, actionWidth, 36f), null, launcherState.Recording ? GlimbarLocalization.Translate("Stop") : GlimbarLocalization.Translate("Record"), IslandHit.ScreenRecord, launcherState.RecordingSupported, launcherState.Recording, opacity, pointer);
		float slotsTop = body.Top + 36f + 12f;
		float slotWidth = (body.Width - 30f) / 6f;
		for (int index = 0; index < 6; index++)
		{
			LaunchSlot slot = index < launcherState.Slots.Count ? launcherState.Slots[index] : LaunchSlot.Empty;
			DrawLaunchSlot(canvas, SKRect.Create(body.Left + (float)index * (slotWidth + 6f), slotsTop, slotWidth, body.Bottom - slotsTop), slot, index, opacity, pointer);
		}
	}

	internal void DrawCaptureActionButton(SKCanvas canvas, SKRect bounds, GlimbarIcon? icon, string label, IslandHit hit, bool enabled, bool recording, float opacity, SKPoint? pointer)
	{
		float enabledOpacity = enabled ? 1f : 0.35f;
		float hover = enabled ? GetHitAlpha(hit, IsPointInRect(pointer, bounds)) : 0f;
		float press = enabled ? GetHitScale(hit, IsPressedHit(hit, pointer, bounds)) : 0f;
		canvas.Save();
		float scale = 1f - 0.05f * press;
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		_fillPaint.Color = recording
			? _dangerRed.WithAlpha((byte)(64f * opacity))
			: GetContrastColor().WithAlpha((byte)((18f + 12f * hover) * opacity * enabledOpacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(13f), _fillPaint);
		float labelWidth = MeasureTextWidth(_captionFont, label);
		float iconX = bounds.MidX - labelWidth / 2f - 9f;
		if (icon.HasValue)
		{
			GlimbarIcon glyph = icon.GetValueOrDefault();
			IconPainter.DrawCenteredIcon(canvas, glyph, iconX, bounds.MidY, 15f, GetForegroundColor().WithAlpha((byte)(230f * opacity * enabledOpacity)));
		}
		else
		{
			if (recording && !ReduceMotion)
			{
				float phase = (float)(_animationClock % 1.2 / 1.2);
				_fillPaint.Color = _dangerRed.WithAlpha((byte)(128f * (1f - phase) * opacity));
				canvas.DrawCircle(iconX, bounds.MidY, 5f + 6f * phase, _fillPaint);
				RequestAnimationFrameIfMotionEnabled("DrawCaptureButton");
			}
			_fillPaint.Color = (recording ? GetForegroundColor() : _dangerRed).WithAlpha((byte)(255f * opacity * enabledOpacity));
			if (recording)
				DrawRoundRect(canvas, SKRect.Create(iconX - 4f, bounds.MidY - 4f, 8f, 8f), 1.5f, _fillPaint);
			else
				canvas.DrawCircle(iconX, bounds.MidY, 5f, _fillPaint);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity * enabledOpacity));
		DrawText(canvas, label, iconX + 11f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Restore();
		if (enabled)
			RegisterHit(hit, bounds);
	}

	private void DrawLaunchSlot(SKCanvas canvas, SKRect bounds, LaunchSlot slot, int index, float opacity, SKPoint? pointer)
	{
		float hover = GetHitAlpha(IslandHit.LaunchSlot, IsPointInRect(pointer, bounds), index);
		float press = GetHitScale(IslandHit.LaunchSlot, IsPressedHit(IslandHit.LaunchSlot, pointer, bounds, index), index);
		SKRect rect = SKRect.Create(bounds.MidX - 21f, bounds.Top + 4f - 3f * hover, 42f, 42f);
		canvas.Save();
		float scale = 1f + 0.06f * hover - 0.1f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		if (slot.IsEmpty)
		{
			_launchSlotDashEffect ??= SKPathEffect.CreateDash([4f, 4f], 0f);
			_hairlineStrokePaint.StrokeWidth = 1.2f;
			_hairlineStrokePaint.PathEffect = _launchSlotDashEffect;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)((64f + 48f * hover) * opacity));
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(12f), _hairlineStrokePaint);
			_hairlineStrokePaint.PathEffect = null;
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Plus, rect.MidX, rect.MidY, 16f, GetForegroundColor().WithAlpha((byte)((112f + 80f * hover) * opacity)));
		}
		else
		{
			SKColor tint = GetIconTint(slot.Icon, GetAccentColor());
			if (hover > 0.01f)
			{
				_launchSlotGlowFilter ??= SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8f);
				_launchSlotGlowPaint ??= new SKPaint
				{
					IsAntialias = true,
					MaskFilter = _launchSlotGlowFilter
				};
				_launchSlotGlowPaint.Color = tint.WithAlpha((byte)(128f * hover * opacity));
				DrawRoundRect(canvas, SKRect.Create(rect.Left + 4f, rect.Top + 10f, rect.Width - 8f, rect.Height - 6f), ScaleByPanelFactor(12f), _launchSlotGlowPaint);
			}
			_fillPaint.Color = Theme.Pill.WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(12f), _fillPaint);
			_fillPaint.Color = tint.WithAlpha((byte)((42f + 26f * hover) * opacity));
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(12f), _fillPaint);
			SKRect dest = SKRect.Inflate(rect, -8f, -8f);
			SKImage? icon = slot.Icon;
			if (icon != null)
				canvas.DrawImage(icon, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			else
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.AppWindow, rect.MidX, rect.MidY, 20f, GetForegroundColor().WithAlpha((byte)(224f * opacity)));
		}
		canvas.Restore();
		string label = slot.IsEmpty ? GlimbarLocalization.Translate("Add") : slot.Label;
		float labelWidth = bounds.Width - 4f;
		if (!slot.IsEmpty || MeasureTextWidth(_captionFont, label) <= labelWidth)
		{
			_textPaint.Color = slot.IsEmpty ? GetMutedTextColor(128, opacity) : GetForegroundColor().WithAlpha((byte)((176f + 79f * hover) * opacity));
			DrawText(canvas, EllipsizeText(label, _captionFont, labelWidth), bounds.MidX, bounds.Top + 42f + 20f, SKTextAlign.Center, _captionFont, _textPaint);
		}
		RegisterHit(IslandHit.LaunchSlot, bounds, index);
	}

	private void DisposeResourcesCore()
	{
		_launchSlotGlowPaint?.Dispose();
		_launchSlotGlowPaint = null;
		_launchSlotGlowFilter?.Dispose();
		_launchSlotGlowFilter = null;
		_launchSlotDashEffect?.Dispose();
		_launchSlotDashEffect = null;
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		if (releaseSurfaces)
			DisposeResourcesCore();
	}

	internal override void DisposeResources() => DisposeResourcesCore();
}
