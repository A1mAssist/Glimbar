using System;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using SkiaSharp;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering.Painters;

internal sealed partial class LiveActivitiesPainter
{
	internal void DrawCircularTimerProgress(SKCanvas canvas, float x, float y, float radius, float progress, float opacity, bool onBreak)
	{
		_hairlineStrokePaint.StrokeWidth = 3f;
		_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(51f * opacity));
		canvas.DrawCircle(x, y, radius, _hairlineStrokePaint);
		if (progress > 0.001f)
		{
			_hairlineStrokePaint.Color = (onBreak ? _liveGreen : GetAccentColor()).WithAlpha((byte)(255f * opacity));
			canvas.DrawArc(SKRect.Create(x - radius, y - radius, radius * 2f, radius * 2f), -90f, 360f * Math.Clamp(progress, 0f, 1f), useCenter: false, _hairlineStrokePaint);
		}
	}

	internal void DrawTimerPill(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		FocusTimer timer = content.Timer;
		float x = bounds.Left + 18f;
		DrawCircularTimerProgress(canvas, x, bounds.MidY, 9f, timer.GetProgress(content.TimerNow), opacity, timer.Phase == TimerPhase.Break);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, FocusTimer.FormatDuration(timer.GetRemaining(content.TimerNow)), x + 18f, bounds.MidY + 5f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string label;
		if (timer.IsPaused)
		{
			label = GlimbarLocalization.Translate("paused");
		}
		else
		{
			label = ((timer.Phase == TimerPhase.Break) ? GlimbarLocalization.Translate("break") : GlimbarLocalization.Translate("focus"));
		}
		DrawText(canvas, label, bounds.Right - 14f, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
	}

}
