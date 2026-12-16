using System;
using System.Globalization;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawAgentAvatar(SKCanvas canvas, SKRect rect, AgentSession session, bool isCompact, float opacity, bool showCheck, DateTimeOffset time, bool isStaticPreview = false)
	{
		SKColor agentColor = GetAgentSessionColor(session);
		float cornerRadius = rect.Width * 0.3f;
		_fillPaint.Color = agentColor.WithAlpha((byte)(48f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(rect, ScaleByPanelFactor(cornerRadius)), _fillPaint);
		DrawAgentGlyph(canvas, session.Agent, rect.MidX, rect.MidY, agentColor, opacity, rect.Width / 26f, session.Label);
		SKRoundRect outline = new SKRoundRect(SKRect.Inflate(rect, 2.5f, 2.5f), ScaleByPanelFactor(cornerRadius + 2.5f));
		SKStrokeCap previousCap = _hairlineStrokePaint.StrokeCap;
		_hairlineStrokePaint.StrokeWidth = 1.6f;
		switch (session.State)
		{
			case AgentState.Working:
				{
					_hairlineStrokePaint.Color = agentColor.WithAlpha((byte)(56f * opacity));
					canvas.DrawRoundRect(outline, _hairlineStrokePaint);
					SKPathMeasure outlineMeasure = GetRoundRectMeasure(outline);
					float perimeter = outlineMeasure.Length;
					float trailEnd = (ReduceMotion ? 0.3f : (isStaticPreview ? ((float)(Math.Floor(_animationClock) * 0.125 % 1.0)) : ((float)(_animationClock * 0.6 % 1.0)))) * perimeter;
					_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
					canvas.Save();
					canvas.Translate(outline.Rect.Left, outline.Rect.Top);
					DrawMeasuredPath(canvas, outlineMeasure, trailEnd - perimeter * 0.34f, trailEnd, perimeter, agentColor.WithAlpha((byte)(112f * opacity)));
					DrawMeasuredPath(canvas, outlineMeasure, trailEnd - perimeter * 0.14f, trailEnd, perimeter, BlendColor(agentColor, SKColors.White, 0.3f).WithAlpha((byte)(255f * opacity)));
					canvas.Restore();
					if (!isStaticPreview)
					{
						RequestAnimationFrameIfMotionEnabled("DrawAgentAvatar");
					}
					break;
				}
			case AgentState.Waiting:
				bool pulse = !ReduceMotion && (time - session.Since).TotalSeconds < 10;
				float intensity = pulse ? 0.75f + 0.25f * MathF.Sin((float)_animationClock * 5f) : 1f;
				_hairlineStrokePaint.Color = _waitingAmber.WithAlpha((byte)(255f * intensity * opacity));
				canvas.DrawRoundRect(outline, _hairlineStrokePaint);
				if (pulse) RequestAnimationFrameIfMotionEnabled();
				break;
			case AgentState.Error:
				_hairlineStrokePaint.Color = _dangerRed.WithAlpha((byte)(224f * opacity));
				canvas.DrawRoundRect(outline, _hairlineStrokePaint);
				break;
			case AgentState.Unknown:
				{
					using (SKPathEffect dashEffect = SKPathEffect.CreateDash(new float[2] { 3f, 3f }, 0f))
					{
						_hairlineStrokePaint.PathEffect = dashEffect;
						_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(80f * opacity));
						canvas.DrawRoundRect(outline, _hairlineStrokePaint);
						_hairlineStrokePaint.PathEffect = null;
					}
					break;
				}
			default:
				{
					if (isCompact)
					{
						_hairlineStrokePaint.Color = _successGreen.WithAlpha((byte)(192f * opacity));
						canvas.DrawRoundRect(outline, _hairlineStrokePaint);
					}
					break;
				}
		}
		_hairlineStrokePaint.StrokeCap = previousCap;
		if (!showCheck)
		{
			return;
		}
		var (badgeColor, badgeGlyph) = session.State switch
		{
			AgentState.Waiting => (_waitingAmber, '!'),
			AgentState.Error => (_dangerRed, '!'),
			_ => (!isCompact) ? (SKColors.Transparent, ' ') : (_successGreen, '✓'),
		};
		if (badgeGlyph != ' ')
		{
			SKPoint badgeCenter = new SKPoint(rect.Right + 1f, rect.Bottom + 1f);
			_fillPaint.Color = BlendColor(Theme.Pill, GetContrastColor(), 0.06f).WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(badgeCenter, 7.5f, _fillPaint);
			_fillPaint.Color = badgeColor.WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(badgeCenter, 6f, _fillPaint);
			if (badgeGlyph == '✓')
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, badgeCenter.X, badgeCenter.Y, 8.5f, GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity)));
				return;
			}
			_hairlineStrokePaint.StrokeWidth = 1.7f;
			_hairlineStrokePaint.StrokeCap = SKStrokeCap.Round;
			_hairlineStrokePaint.Color = GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity));
			canvas.DrawLine(badgeCenter.X, badgeCenter.Y - 3f, badgeCenter.X, badgeCenter.Y + 0.6f, _hairlineStrokePaint);
			canvas.DrawPoint(badgeCenter.X, badgeCenter.Y + 3f, _hairlineStrokePaint);
			_hairlineStrokePaint.StrokeCap = previousCap;
		}
	}

	private SKPathMeasure GetRoundRectMeasure(SKRoundRect bounds)
	{
		var key = (bounds.Rect.Width, bounds.Rect.Height, Radius: bounds.GetRadii(SKRoundRectCorner.UpperLeft).X);
		if (_roundRectMeasureCache.TryGetValue(key, out var cached))
		{
			return cached.Measure;
		}
		if (_roundRectMeasureCache.Count >= 8)
		{
			ClearRoundRectMeasureCache();
		}
		_measurePathBuilder.Reset();
		_measurePathBuilder.AddRoundRect(new SKRoundRect(SKRect.Create(0f, 0f, key.Width, key.Height), key.Radius));
		SKPath path = _measurePathBuilder.Detach();
		SKPathMeasure measure = new SKPathMeasure(path);
		_roundRectMeasureCache[key] = (path, measure);
		return measure;
	}

	private void ClearRoundRectMeasureCache()
	{
		foreach (var entry in _roundRectMeasureCache.Values)
		{
			entry.Measure.Dispose();
			entry.Path.Dispose();
		}
		_roundRectMeasureCache.Clear();
	}

	private void DrawMeasuredPath(SKCanvas canvas, SKPathMeasure measure, float startDistance, float endDistance, float pathLength, SKColor color)
	{
		_measurePathBuilder.Reset();
		if (startDistance < 0f)
		{
			measure.GetSegment(pathLength + startDistance, pathLength, _measurePathBuilder, startWithMoveTo: true);
			measure.GetSegment(0f, endDistance, _measurePathBuilder, startWithMoveTo: true);
		}
		else
		{
			measure.GetSegment(startDistance, endDistance, _measurePathBuilder, startWithMoveTo: true);
		}
		using SKPath path = _measurePathBuilder.Detach();
		_hairlineStrokePaint.Color = color;
		canvas.DrawPath(path, _hairlineStrokePaint);
	}

	private void DrawAgentGlyph(SKCanvas canvas, AgentKind kind, float centerX, float centerY, SKColor color, float opacity, float scale, string label = "")
	{
		SKColor ink = color.WithAlpha((byte)((float)(int)color.Alpha * opacity));
		switch (kind)
		{
			case AgentKind.Claude:
				{
					_hairlineStrokePaint.StrokeWidth = 2f * scale;
					_hairlineStrokePaint.Color = ink;
					for (int ray = 0; ray < 6; ray++)
					{
						float angle = (float)ray * MathF.PI / 6f * 2f + MathF.PI / 12f;
						canvas.DrawLine(centerX, centerY, centerX + MathF.Cos(angle) * 7f * scale, centerY + MathF.Sin(angle) * 7f * scale, _hairlineStrokePaint);
					}
					break;
				}
			case AgentKind.Codex:
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Terminal, centerX, centerY, 15f * scale, ink);
				break;
			case AgentKind.Antigravity:
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Rocket, centerX, centerY, 14f * scale, ink);
				break;
			case AgentKind.Custom:
				{
					_textPaint.Color = ink;
					string initial = ((label.Length > 0) ? StringInfo.GetNextTextElement(label).ToUpperInvariant() : "?");
					canvas.Save();
					canvas.Scale(scale, scale, centerX, centerY);
					DrawText(canvas, initial, centerX, centerY + 5f, SKTextAlign.Center, _bodyFont, _textPaint);
					canvas.Restore();
					break;
				}
			default:
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Zap, centerX, centerY, 14f * scale, ink, true);
				break;
		}
	}
}
