using System;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private float DrawActionButton(SKCanvas canvas, float left, float centerY, string label, GlimbarIcon? icon, bool primary, IslandHit hit, float opacity, SKPoint? pointer)
	{
		float width = MeasureTextWidth(_captionFont, label) + ((!icon.HasValue) ? 22f : 38f);
		SKRect buttonBounds = SKRect.Create(left, centerY - 12f, width, 24f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, buttonBounds));
		float press = GetHitScale(hit, IsPressedHit(hit, pointer, buttonBounds));
		canvas.Save();
		float scale = 1f - 0.07f * press;
		canvas.Scale(scale, scale, buttonBounds.MidX, buttonBounds.MidY);
		_fillPaint.Color = (primary ? ((hover > 0.5f) ? GetContrastColor() : GetForegroundColor()).WithAlpha((byte)(255f * opacity)) : GetContrastColor().WithAlpha((byte)((23f + 23f * hover) * opacity)));
		DrawRoundRect(canvas, buttonBounds, ScaleByPanelFactor(12f), _fillPaint);
		SKColor ink = (primary ? GetInvertedForegroundColor() : GetForegroundColor());
		float textLeft = buttonBounds.Left + 11f;
		if (icon is GlimbarIcon buttonIcon)
		{
			IconPainter.DrawCenteredIcon(canvas, buttonIcon, buttonBounds.Left + 18f, centerY, 13f, ink.WithAlpha((byte)(255f * opacity)));
			textLeft = buttonBounds.Left + 28f;
		}
		_textPaint.Color = ink.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label, textLeft, centerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Restore();
		RegisterHit(hit, buttonBounds);
		return buttonBounds.Right;
	}

	private float DrawIconButton(SKCanvas canvas, float left, float centerY, GlimbarIcon icon, IslandHit hit, float opacity, SKPoint? pointer, bool selected = false)
	{
		SKRect buttonBounds = SKRect.Create(left, centerY - 12f, 24f, 24f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, buttonBounds));
		float press = GetHitScale(hit, IsPressedHit(hit, pointer, buttonBounds));
		if (selected)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, buttonBounds, ScaleByPanelFactor(8f), _fillPaint);
		}
		else
		{
			DrawHoverHighlight(canvas, buttonBounds, 8f, hover, opacity);
		}
		canvas.Save();
		float scale = 1f - 0.15f * press;
		canvas.Scale(scale, scale, buttonBounds.MidX, buttonBounds.MidY);
		IconPainter.DrawCenteredIcon(canvas, icon, buttonBounds.MidX, buttonBounds.MidY, 14f, (selected ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((selected ? 255f : (176f + 79f * hover)) * opacity)));
		canvas.Restore();
		RegisterHit(hit, buttonBounds);
		return buttonBounds.Left;
	}

	private void DrawPillButton(SKCanvas canvas, SKRect bounds, string label, bool primary, bool enabled, IslandHit hit, float opacity)
	{
		DrawPillButtonBackground(canvas, bounds, label, primary, enabled ? 1f : 0.35f, opacity);
		if (enabled)
		{
			RegisterHit(hit, bounds);
		}
	}

	private void DrawPillButtonBackground(SKCanvas canvas, SKRect bounds, string label, bool primary, float enabledOpacity, float opacity)
	{
		float radius = MathF.Min(bounds.Height / 2f, 12f);
		if (primary)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity * enabledOpacity));
			DrawRoundRect(canvas, bounds, ScaleByPanelFactor(radius), _fillPaint);
		}
		else
		{
			DrawRoundedOutline(canvas, bounds, radius, opacity * enabledOpacity);
		}
		_textPaint.Color = (primary ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((float)(primary ? 255 : 230) * opacity * enabledOpacity));
		DrawText(canvas, label, bounds.MidX, bounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private void DrawRoundedOutline(SKCanvas canvas, SKRect bounds, float radius, float opacity)
	{
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(46f * opacity));
		DrawRoundRect(canvas, SKRect.Inflate(bounds, -0.5f, -0.5f), ScaleByPanelFactor(radius), _hairlineStrokePaint);
	}

	private void DrawHoverHighlight(SKCanvas canvas, SKRect bounds, float radius, float hover, float opacity)
	{
		if (!(hover <= 0.003f))
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(46f * hover * opacity));
			DrawRoundRect(canvas, bounds, ScaleByPanelFactor(radius), _fillPaint);
		}
	}
}
