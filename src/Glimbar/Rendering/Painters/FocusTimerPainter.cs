using System;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class FocusTimerPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private SKPaint? _glowPaint;
	private SKMaskFilter? _glowFilter;
	private int _completedSessions = -1;
	private double _celebrationStartedAt = double.NegativeInfinity;
	private SKRect _celebrationBounds;

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, SKPoint? pointer)
	{
		byte alpha = (byte)(255f * opacity);
		FocusTimer timer = content.Timer;
		float dialX = bounds.Left + 36f;
		float midY = bounds.MidY;
		SKColor accent = ((timer.Phase == TimerPhase.Break) ? _liveGreen : GetAccentColor());
		_hairlineStrokePaint.StrokeWidth = 4f;
		_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(26f * opacity));
		canvas.DrawCircle(dialX, midY, 24f, _hairlineStrokePaint);
		float progress = (timer.IsActive() ? Math.Clamp(timer.GetProgress(content.TimerNow), 0f, 1f) : 0f);
		SKRect oval = SKRect.Create(dialX - 24f, midY - 24f, 48f, 48f);
		if (progress > 0.001f)
		{
			if (timer.IsRunning())
			{
				_glowFilter ??= SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3.5f);
				_glowPaint ??= new SKPaint
				{
					IsAntialias = true,
					Style = SKPaintStyle.Stroke,
					StrokeWidth = 5f,
					StrokeCap = SKStrokeCap.Round,
					MaskFilter = _glowFilter
				};
				_glowPaint.Color = accent.WithAlpha((byte)(153f * opacity));
				canvas.DrawArc(oval, -90f, 360f * progress, useCenter: false, _glowPaint);
			}
			_hairlineStrokePaint.Color = accent.WithAlpha(alpha);
			_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
			canvas.DrawArc(oval, -90f, 360f * progress, useCenter: false, _hairlineStrokePaint);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, FocusTimer.FormatDuration(timer.GetRemaining(content.TimerNow)), dialX, midY + 4f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		float textLeft = dialX + 24f + 12f;
		string phaseLabel = timer.Phase switch
		{
			TimerPhase.Focus => timer.IsPaused ? GlimbarLocalization.Translate("Focus, paused") : GlimbarLocalization.Translate("Focus"),
			TimerPhase.Break => timer.IsPaused ? GlimbarLocalization.Translate("Break, paused") : GlimbarLocalization.Translate("Break"),
			_ => GlimbarLocalization.Translate("Focus timer"),
		};
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(phaseLabel, _bodyFont, bounds.Right - 8f - textLeft), textLeft, bounds.Top + 21f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string sessionSummary;
		if (timer.CompletedSessions <= 0)
		{
			sessionSummary = $"{timer.FocusSeconds / 60} + {timer.BreakSeconds / 60} min";
		}
		else
		{
			sessionSummary = GlimbarLocalization.TranslateFormat("{0} done", timer.CompletedSessions);
		}
		DrawText(canvas, sessionSummary, textLeft, bounds.Top + 35f, SKTextAlign.Left, _captionFont, _textPaint);
		float controlsY = bounds.Bottom - 18f;
		SKRect toggleButton = SKRect.Create(textLeft, controlsY - 11f, 22f, 22f);
		float hover = GetHitAlpha(IslandHit.TimerToggle, IsPointInRect(pointer, SKRect.Inflate(toggleButton, 4f, 4f)));
		float press = GetHitScale(IslandHit.TimerToggle, IsPressedHit(IslandHit.TimerToggle, pointer, SKRect.Inflate(toggleButton, 4f, 4f)));
		canvas.Save();
		float buttonScale = 1f - 0.12f * press;
		canvas.Scale(buttonScale, buttonScale, toggleButton.MidX, toggleButton.MidY);
		_fillPaint.Color = ((hover > 0.5f) ? GetContrastColor() : GetForegroundColor()).WithAlpha(alpha);
		canvas.DrawOval(toggleButton, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, timer.IsRunning() ? GlimbarIcon.Pause : GlimbarIcon.Play, toggleButton.MidX + (timer.IsRunning() ? 0f : 0.8f), toggleButton.MidY, 11f, GetInvertedForegroundColor().WithAlpha(alpha), true);
		canvas.Restore();
		RegisterHit(IslandHit.TimerToggle, SKRect.Inflate(toggleButton, 4f, 4f));
		SKRect secondaryButton = SKRect.Create(toggleButton.Right + 6f, controlsY - 11f, 22f, 22f);
		if (timer.IsActive())
		{
			DrawTimerButton(canvas, secondaryButton, GlimbarIcon.Refresh, IslandHit.TimerReset, opacity, pointer);
		}
		else
		{
			DrawTimerButton(canvas, secondaryButton, GlimbarIcon.Minus, IslandHit.TimerShorter, opacity, pointer);
			DrawTimerButton(canvas, SKRect.Create(secondaryButton.Right + 2f, secondaryButton.Top, 22f, 22f), GlimbarIcon.Plus, IslandHit.TimerLonger, opacity, pointer);
		}
		if (!_renderingWidget)
		{
			if (_completedSessions >= 0 && timer.CompletedSessions > _completedSessions && !ReduceMotion)
			{
				_celebrationStartedAt = _animationClock;
				_celebrationBounds = bounds;
			}
			_completedSessions = timer.CompletedSessions;
		}
	}

	private void DrawTimerButton(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, IslandHit hit, float opacity, SKPoint? pointer)
	{
		SKRect hitBounds = SKRect.Inflate(bounds, 2f, 4f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, hitBounds));
		float press = GetHitScale(hit, IsPressedHit(hit, pointer, hitBounds));
		DrawHoverHighlight(canvas, bounds, 8f, MathF.Max(0.35f, hover), opacity);
		canvas.Save();
		float scale = 1f - 0.15f * press;
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, 13f, GetForegroundColor().WithAlpha((byte)((176f + 79f * hover) * opacity)));
		canvas.Restore();
		RegisterHit(hit, hitBounds);
	}

	internal void DrawCompletionConfetti(SKCanvas canvas, float opacity)
	{
		float elapsed = (float)(_animationClock - _celebrationStartedAt);
		if (!(elapsed < 0f) && !(elapsed > 1.3f))
		{
			RequestRedraw();
			SKColor[] colors = new SKColor[6]
			{
				GetAccentColor(),
				_pinOrange,
				_liveGreen,
				_seriesBlue,
				_seriesPurple,
				GetForegroundColor()
			};
			SKPoint origin = new SKPoint(_celebrationBounds.Left + 36f, _celebrationBounds.MidY);
			float fade = 1f - MathF.Pow(elapsed / 1.3f, 2f);
			for (int index = 0; index < 22; index++)
			{
				float angle = -MathF.PI / 2f + ((float)index / 21f - 0.5f) * 2.6f + MathF.Sin((float)index * 7.3f) * 0.2f;
				float speed = 70f + 50f * (0.5f + 0.5f * MathF.Sin((float)index * 3.1f));
				float x = origin.X + MathF.Cos(angle) * speed * elapsed;
				float y = origin.Y + MathF.Sin(angle) * speed * elapsed + 120f * elapsed * elapsed;
				float size = 2.5f + (float)(index % 3);
				_fillPaint.Color = colors[index % colors.Length].WithAlpha((byte)(255f * fade * opacity));
				canvas.DrawRect(SKRect.Create(x - size / 2f, y - size / 2f, size, size), _fillPaint);
			}
		}
	}

	internal override void DisposeResources()
	{
		_glowPaint?.Dispose();
		_glowPaint = null;
		_glowFilter?.Dispose();
		_glowFilter = null;
	}
}
