using System;
using System.Collections.Generic;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawChatPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKRect panel = new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		ChatPanelState chat = content.Chat;
		SKPoint? pointer = GetPanelPointer();
		IReadOnlyList<string> statusLines = !chat.Running
			? [GlimbarLocalization.Translate("Chat overlay is stopped.")]
			: chat.Status.Count <= 0 ? [GlimbarLocalization.Translate("Connecting to chat…")] : chat.Status;
		SKRect statusBounds = new SKRect(panel.Left, panel.Top, panel.Right, panel.Bottom - 40f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(16f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(statusBounds, ScaleByPanelFactor(16f)), _fillPaint);
		SKPoint indicatorCenter = new SKPoint(statusBounds.Left + 28f, statusBounds.MidY);
		if (chat.Running)
		{
			float pulseProgress = (ReduceMotion ? 0.5f : ((float)(_animationClock % 1.6 / 1.6)));
			_fillPaint.Color = _dangerRed.WithAlpha((byte)(96f * (1f - pulseProgress) * opacity));
			canvas.DrawCircle(indicatorCenter, 9f + 9f * pulseProgress, _fillPaint);
			_fillPaint.Color = _dangerRed.WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(indicatorCenter, 8f, _fillPaint);
			if (!ReduceMotion)
			{
				RequestAnimationFrameIfMotionEnabled("DrawChatPanel");
			}
		}
		else
		{
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(85f * opacity));
			canvas.DrawCircle(indicatorCenter, 8f, _hairlineStrokePaint);
		}
		float textLeft = statusBounds.Left + 50f;
		float baseline = statusBounds.MidY - (float)(Math.Min(statusLines.Count, 3) - 1) * 8.5f + 4f;
		for (int line = 0; line < Math.Min(statusLines.Count, 3); line++)
		{
			_textPaint.Color = ((line == 0) ? GetForegroundColor().WithAlpha((byte)(240f * opacity)) : GetMutedTextColor(153, opacity));
			DrawText(canvas, EllipsizeText(statusLines[line], (line == 0) ? _bodyFont : _captionFont, statusBounds.Right - 12f - textLeft), textLeft, baseline, SKTextAlign.Left, (line == 0) ? _bodyFont : _captionFont, _textPaint);
			baseline += 17f;
		}
		float actionsY = panel.Bottom - 14f;
		float buttonLeft = panel.Left;
		if (chat.Running)
		{
			buttonLeft = DrawActionButton(canvas, buttonLeft, actionsY, chat.DrawerOpen ? GlimbarLocalization.Translate("Hide chat") : GlimbarLocalization.Translate("Show chat"), GlimbarIcon.Message, !chat.DrawerOpen, IslandHit.ChatShow, opacity, pointer) + 6f;
		}
		DrawActionButton(canvas, buttonLeft, actionsY, chat.Running ? GlimbarLocalization.Translate("Stop") : GlimbarLocalization.Translate("Start"), chat.Running ? GlimbarIcon.Square : GlimbarIcon.Play, !chat.Running, IslandHit.ChatStop, opacity, pointer);
	}
}
