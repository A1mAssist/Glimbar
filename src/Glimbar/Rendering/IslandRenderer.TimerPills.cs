using System;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using SkiaSharp;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawCircularTimerProgress(SKCanvas canvas, float x, float y, float radius, float progress, float opacity, bool onBreak)
	{
		_hairlineStrokePaint.StrokeWidth = 3f;
		_hairlineStrokePaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
		canvas.DrawCircle(x, y, radius, _hairlineStrokePaint);
		if (progress > 0.001f)
		{
			_hairlineStrokePaint.Color = (onBreak ? _liveGreen : GetAccentColor()).WithAlpha((byte)(255f * opacity));
			canvas.DrawArc(SKRect.Create(x - radius, y - radius, radius * 2f, radius * 2f), -90f, 360f * Math.Clamp(progress, 0f, 1f), useCenter: false, _hairlineStrokePaint);
		}
	}

	private void DrawTimerPill(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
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

	private void DrawCompactTimer(SKCanvas canvas, float right, float centerY, float opacity, PanelContent content)
	{
		FocusTimer timer = content.Timer;
		string label = FocusTimer.FormatDuration(timer.GetRemaining(content.TimerNow));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label, right - 2f, centerY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		float width = MeasureTextWidth(_monoCaptionFont, label);
		DrawCircularTimerProgress(canvas, right - width - 12f, centerY, 7f, timer.GetProgress(content.TimerNow), opacity, timer.Phase == TimerPhase.Break);
	}

	private float MeasureCompactTimer(PanelContent content)
	{
		return 2f + MeasureTextWidth(_monoCaptionFont, FocusTimer.FormatDuration(content.Timer.GetRemaining(content.TimerNow))) + 12f + 7f;
	}
}
