using System;
using System.Globalization;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class AgentsPainter
{
	private SKPathEffect? _agentUnknownDashEffect;
	private SKShader? _agentRimShader;
	private SKColor _agentRimKey;
	private SKPath? _agentRimPath;
	private (SKRect Rim, float Radius) _agentRimGeometry;
	private readonly SKColor[] _agentRimColors = new SKColor[5];
	private static readonly float[] _agentRimPositions = [0f, 0.56f, 0.72f, 0.84f, 1f];
	private const float _kikiStrokeWidth = 1.8f;
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _claudeLogo = new(() => CreateAgentBrandGlyph(IconPaths.Claude));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _openAiLogo = new(() => CreateAgentBrandGlyph(IconPaths.OpenAi));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _antigravityLogo = new(() => CreateAgentBrandGlyph(IconPaths.Antigravity));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _geminiLogo = new(() => CreateAgentBrandGlyph(IconPaths.Gemini));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _copilotLogo = new(() => CreateAgentBrandGlyph(IconPaths.Copilot));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _ohMyPiLogo = new(() => CreateAgentBrandGlyph(IconPaths.OhMyPi));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _piLogo = new(() => CreateAgentBrandGlyph(IconPaths.Pi));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _kikiLogo = new(() => CreateAgentBrandGlyph(IconPaths.Kiki));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _kimiLogo = new(() => CreateAgentBrandGlyph(IconPaths.Kimi));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _qwenLogo = new(() => CreateAgentBrandGlyph(IconPaths.Qwen));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _deepSeekLogo = new(() => CreateAgentBrandGlyph(IconPaths.DeepSeek));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _openCodeLogo = new(() => CreateAgentBrandGlyph(IconPaths.OpenCode));
	private static readonly Lazy<(SKPath Path, SKRect Bounds)> _zCodeLogo = new(() => CreateAgentBrandGlyph(IconPaths.ZCode));

	private static (SKPath Path, SKRect Bounds) CreateAgentBrandGlyph(string pathData)
	{
		SKPath path = SKPath.ParseSvgPathData(pathData) ?? new SKPath();
		return (path, path.IsEmpty ? default : path.TightBounds);
	}

	internal SKColor GetAvatarColor(AgentSession session) => ResolveAgentColorForTheme(GetAgentSessionColor(session));

	internal void DrawAgentAvatar(SKCanvas canvas, SKRect rect, AgentSession session, bool isCompact, float opacity, bool showCheck)
	{
		SKColor agentColor = GetAvatarColor(session);
		float cornerRadius = rect.Width * 0.3f;
		float tileAlpha = 48f;
		bool working = session.State == AgentState.Working;
		if (working && !ReduceMotion)
		{
			float breath = 0.5f + 0.5f * MathF.Sin((float)_animationClock * MathF.PI - MathF.PI / 2f);
			tileAlpha = 38f + 24f * breath;
			RequestAnimationFrameIfMotionEnabled("DrawAgentAvatar");
		}
		_fillPaint.Color = agentColor.WithAlpha((byte)(tileAlpha * opacity));
		DrawRoundRect(canvas, rect, ScaleByPanelFactor(cornerRadius), _fillPaint);
		DrawAgentGlyph(canvas, session.Agent, rect.MidX, rect.MidY, agentColor, opacity, rect.Width / 26f, session.Label);
		if (working)
			DrawAgentWorkingRim(canvas, rect, agentColor, opacity);
		if (session.State == AgentState.Unknown)
		{
			SKRect outlineBounds = SKRect.Inflate(rect, 2.5f, 2.5f);
			float outlineRadius = ScaleByPanelFactor(cornerRadius + 2.5f);
			_agentUnknownDashEffect ??= SKPathEffect.CreateDash([3f, 3f], 0f);
			_hairlineStrokePaint.StrokeWidth = 1.6f;
			_hairlineStrokePaint.PathEffect = _agentUnknownDashEffect;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(80f * opacity));
			DrawRoundRect(canvas, outlineBounds, outlineRadius, _hairlineStrokePaint);
			_hairlineStrokePaint.PathEffect = null;
		}
		if (!showCheck)
		{
			if (session.State is AgentState.Waiting or AgentState.Error)
			{
				SKPoint dotCenter = new SKPoint(rect.Right - 0.5f, rect.Bottom - 0.5f);
				float cutoutRadius = MathF.Max(3.6f, rect.Width * 0.16f);
				_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.06f).WithAlpha((byte)(255f * opacity));
				canvas.DrawCircle(dotCenter, cutoutRadius, _fillPaint);
				_fillPaint.Color = (session.State == AgentState.Waiting ? IslandPaintColors.WaitingAmber : _dangerRed).WithAlpha((byte)(255f * opacity));
				canvas.DrawCircle(dotCenter, cutoutRadius - 1.25f, _fillPaint);
			}
			return;
		}
		SKStrokeCap previousCap = _hairlineStrokePaint.StrokeCap;
		var (badgeColor, badgeGlyph) = session.State switch
		{
			AgentState.Waiting => (IslandPaintColors.WaitingAmber, '!'),
			AgentState.Error => (_dangerRed, '!'),
			_ => !isCompact ? (SKColors.Transparent, ' ') : (_successGreen, '✓'),
		};
		if (badgeGlyph != ' ')
		{
			SKPoint badgeCenter = new SKPoint(rect.Right + 1f, rect.Bottom + 1f);
			_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.06f).WithAlpha((byte)(255f * opacity));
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

	private void DrawAgentWorkingRim(SKCanvas canvas, SKRect rect, SKColor color, float opacity)
	{
		const float inset = 0.6f;
		const float stroke = 1.15f;
		SKRect rim = SKRect.Inflate(rect, -inset, -inset);
		float radius = MathF.Max(0.5f, ScaleByPanelFactor(rect.Width * 0.3f - inset));
		SKColor baseColor = IslandPaintColors.Blend(color, SKColors.White, 0.10f);
		if (ReduceMotion)
		{
			_hairlineStrokePaint.StrokeWidth = stroke;
			_hairlineStrokePaint.Color = baseColor.WithAlpha((byte)Math.Clamp(120f * opacity, 0f, 255f));
			canvas.DrawRoundRect(rim, radius, radius, _hairlineStrokePaint);
			return;
		}
		byte scaled(float alpha) => (byte)Math.Clamp(alpha * opacity, 0f, 255f);
		SKColor key = color.WithAlpha((byte)Math.Clamp(opacity * 255f, 0f, 255f));
		if (_agentRimShader is null || _agentRimKey != key)
		{
			SKColor peakColor = IslandPaintColors.Blend(color, SKColors.White, 0.60f);
			_agentRimColors[0] = baseColor.WithAlpha(scaled(85f));
			_agentRimColors[1] = baseColor.WithAlpha(scaled(85f));
			_agentRimColors[2] = peakColor.WithAlpha(scaled(255f));
			_agentRimColors[3] = baseColor.WithAlpha(scaled(150f));
			_agentRimColors[4] = baseColor.WithAlpha(scaled(85f));
			_agentRimShader?.Dispose();
			_agentRimShader = SKShader.CreateSweepGradient(SKPoint.Empty, _agentRimColors, _agentRimPositions);
			_agentRimKey = key;
		}
		if (_agentRimPath is null || _agentRimGeometry != (rim, radius))
		{
			const float halfStroke = stroke * 0.5f;
			float innerRadius = MathF.Max(0.5f, radius - halfStroke);
			using var ringBuilder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
			ringBuilder.AddRoundRect(SKRect.Inflate(rim, halfStroke, halfStroke), radius + halfStroke, radius + halfStroke);
			ringBuilder.AddRoundRect(SKRect.Inflate(rim, -halfStroke, -halfStroke), innerRadius, innerRadius);
			var ring = ringBuilder.Detach();
			_agentRimPath?.Dispose();
			_agentRimPath = ring;
			_agentRimGeometry = (rim, radius);
		}
		int save = canvas.Save();
		canvas.ClipPath(_agentRimPath, SKClipOperation.Intersect, antialias: true);
		canvas.Translate(rect.MidX, rect.MidY);
		canvas.RotateDegrees((float)(_animationClock * 180.0 % 360.0));
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = _agentRimShader;
		canvas.DrawRect(-rect.Width, -rect.Width, rect.Width * 2f, rect.Width * 2f, _fillPaint);
		_fillPaint.Shader = null;
		canvas.RestoreToCount(save);
	}

	internal void DrawAgentBrandGlyph(SKCanvas canvas, AgentKind kind, float centerX, float centerY, float size, SKColor color)
	{
		color = ResolveAgentColorForTheme(color);
		Lazy<(SKPath Path, SKRect Bounds)>? source = kind switch
		{
			AgentKind.Claude => _claudeLogo,
			AgentKind.Codex => _openAiLogo,
			AgentKind.Antigravity => _antigravityLogo,
			AgentKind.Gemini => _geminiLogo,
			AgentKind.Copilot => _copilotLogo,
			AgentKind.OhMyPi => _ohMyPiLogo,
			AgentKind.Pi => _piLogo,
			AgentKind.Kiki => _kikiLogo,
			AgentKind.KimiCode => _kimiLogo,
			AgentKind.QwenCode => _qwenLogo,
			AgentKind.DeepSeekHarness => _deepSeekLogo,
			AgentKind.OpenCode => _openCodeLogo,
			AgentKind.ZCode => _zCodeLogo,
			_ => null
		};
		if (source is null)
			return;
		var (path, bounds) = source.Value;
		if (path.IsEmpty)
			return;
		float strokeWidth = kind == AgentKind.Kiki ? _kikiStrokeWidth : 0f;
		float extent = MathF.Max(bounds.Width, bounds.Height) + strokeWidth;
		if (extent <= 0f)
			return;
		canvas.Save();
		canvas.Translate(centerX, centerY);
		canvas.Scale(size / extent);
		canvas.Translate(-bounds.MidX, -bounds.MidY);
		SKPaintStyle previousStyle = _fillPaint.Style;
		float previousStrokeWidth = _fillPaint.StrokeWidth;
		SKStrokeJoin previousStrokeJoin = _fillPaint.StrokeJoin;
		SKStrokeCap previousStrokeCap = _fillPaint.StrokeCap;
		_fillPaint.Color = color;
		if (strokeWidth > 0f)
		{
			_fillPaint.Style = SKPaintStyle.Stroke;
			_fillPaint.StrokeWidth = strokeWidth;
			_fillPaint.StrokeJoin = SKStrokeJoin.Round;
			_fillPaint.StrokeCap = SKStrokeCap.Round;
		}
		else
		{
			_fillPaint.Style = SKPaintStyle.Fill;
		}
		canvas.DrawPath(path, _fillPaint);
		_fillPaint.Style = previousStyle;
		_fillPaint.StrokeWidth = previousStrokeWidth;
		_fillPaint.StrokeJoin = previousStrokeJoin;
		_fillPaint.StrokeCap = previousStrokeCap;
		canvas.Restore();
	}

	private void DrawAgentGlyph(SKCanvas canvas, AgentKind kind, float centerX, float centerY, SKColor color, float opacity, float scale, string label = "")
	{
		color = ResolveAgentColorForTheme(color);
		SKColor ink = color.WithAlpha((byte)((float)(int)color.Alpha * opacity));
		switch (kind)
		{
			case AgentKind.Claude:
			case AgentKind.Codex:
			case AgentKind.Antigravity:
			case AgentKind.OhMyPi:
			case AgentKind.Pi:
			case AgentKind.Kiki:
			case AgentKind.Gemini:
			case AgentKind.Copilot:
			case AgentKind.QwenCode:
			case AgentKind.KimiCode:
			case AgentKind.DeepSeekHarness:
			case AgentKind.OpenCode:
			case AgentKind.ZCode:
				DrawAgentBrandGlyph(canvas, kind, centerX, centerY, 14.5f * scale, ink);
				break;
			case AgentKind.Custom:
			{
				_textPaint.Color = ink;
				string initial = label.Length > 0 ? StringInfo.GetNextTextElement(label).ToUpperInvariant() : "?";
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

	private void DisposeAvatarResources()
	{
		_agentRimPath?.Dispose();
		_agentRimPath = null;
		_agentRimShader?.Dispose();
		_agentRimShader = null;
		_agentUnknownDashEffect?.Dispose();
		_agentUnknownDashEffect = null;
	}
}
