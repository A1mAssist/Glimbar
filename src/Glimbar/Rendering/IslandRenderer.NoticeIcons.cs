using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Agents;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private readonly Dictionary<(SKRect Bounds, SKColor Top, SKColor Bottom), SKShader> _noticeIconGradientShaders = new();

	private SKShader GetNoticeIconGradient(SKRect bounds, SKColor top, SKColor bottom)
	{
		var key = (bounds, top, bottom);
		if (_noticeIconGradientShaders.TryGetValue(key, out SKShader? shader))
		{
			return shader;
		}
		if (_noticeIconGradientShaders.Count >= 32)
		{
			ClearNoticeIconGradientShaders();
		}
		shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Right, bounds.Bottom), new SKColor[2] { top, bottom }, SKShaderTileMode.Clamp);
		_noticeIconGradientShaders[key] = shader;
		return shader;
	}

	private void ClearNoticeIconGradientShaders()
	{
		foreach (SKShader shader in _noticeIconGradientShaders.Values)
		{
			shader.Dispose();
		}
		_noticeIconGradientShaders.Clear();
	}

	private void DrawNoticeIcon(SKCanvas canvas, SKRect bounds, NotificationItem item, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		SKImage? icon = item.Icon;
		if (icon != null)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
			DrawRoundRect(canvas, bounds, ScaleByPanelFactor(8f), _fillPaint);
			canvas.Save();
			ClipRoundRect(canvas, SKRect.Inflate(bounds, -3f, -3f), ScaleByPanelFactor(6f));
			canvas.DrawImage(icon, GetAspectFillRect(icon, SKRect.Inflate(bounds, -3f, -3f)), _mipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
			canvas.Restore();
			return;
		}
		SKColor color = NoticeIconPalette[(uint)GetPaletteSeed(item.AppName) % (uint)NoticeIconPalette.Length];
		SKShader shader = GetNoticeIconGradient(bounds, color.WithAlpha(alpha), BlendColor(color, SKColors.Black, 0.35f).WithAlpha(alpha));
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = shader;
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(8f), _fillPaint);
		_fillPaint.Shader = null;
		if (item.Glyph != NoticeGlyph.None)
		{
			DrawNoticeGlyph(canvas, item.Glyph, bounds.MidX, bounds.MidY, 15f, SKColors.White.WithAlpha(alpha));
			return;
		}
		_textPaint.Color = SKColors.White.WithAlpha(alpha);
		DrawText(canvas, (item.AppName.Length > 0) ? item.AppName.Substring(0, 1).ToUpperInvariant() : "•", bounds.MidX, bounds.MidY + 5f, SKTextAlign.Center, _bodyFont, _textPaint);
	}

	private void DrawNoticeGlyph(SKCanvas canvas, NoticeGlyph glyph, float x, float y, float size, SKColor color)
	{
		if (GetNoticeAgentKind(glyph) is AgentKind agentKind)
		{
			_painters.Agents.DrawAgentBrandGlyph(canvas, agentKind, x, y, size, color);
			return;
		}
		GlimbarIcon? iconGlyph = glyph switch
		{
			NoticeGlyph.Files => GlimbarIcon.Folder,
			NoticeGlyph.Phone => GlimbarIcon.Smartphone,
			NoticeGlyph.Message => GlimbarIcon.Message,
			NoticeGlyph.Script => GlimbarIcon.Terminal,
			NoticeGlyph.Media => GlimbarIcon.Video,
			NoticeGlyph.Chart => GlimbarIcon.TrendingUp,
			NoticeGlyph.Audio => GlimbarIcon.Volume,
			NoticeGlyph.Power => GlimbarIcon.Zap,
			NoticeGlyph.Colour => GlimbarIcon.Palette,
			NoticeGlyph.Reminder => GlimbarIcon.Bell,
			NoticeGlyph.Camera => GlimbarIcon.Camera,
			NoticeGlyph.Download => GlimbarIcon.Download,
			NoticeGlyph.Web => GlimbarIcon.Globe,
			NoticeGlyph.Warning => GlimbarIcon.AlertTriangle,
			_ => null,
		};
		if (iconGlyph is GlimbarIcon icon)
		{
			IconPainter.DrawCenteredIcon(canvas, icon, x, y, size, color);
		}
	}

	private static AgentKind? GetNoticeAgentKind(NoticeGlyph glyph) => glyph switch
	{
		NoticeGlyph.AgentClaude => AgentKind.Claude,
		NoticeGlyph.AgentCodex => AgentKind.Codex,
		NoticeGlyph.AgentAntigravity => AgentKind.Antigravity,
		NoticeGlyph.AgentOhMyPi => AgentKind.OhMyPi,
		NoticeGlyph.AgentPi => AgentKind.Pi,
		NoticeGlyph.AgentKiki => AgentKind.Kiki,
		NoticeGlyph.AgentGemini => AgentKind.Gemini,
		NoticeGlyph.AgentCopilot => AgentKind.Copilot,
		NoticeGlyph.AgentQwenCode => AgentKind.QwenCode,
		NoticeGlyph.AgentKimiCode => AgentKind.KimiCode,
		NoticeGlyph.AgentDeepSeekHarness => AgentKind.DeepSeekHarness,
		NoticeGlyph.AgentOpenCode => AgentKind.OpenCode,
		NoticeGlyph.AgentZCode => AgentKind.ZCode,
		_ => null
	};

	private string FormatNoticeTime(DateTimeOffset time)
	{
		if (!NoticeClockTime)
		{
			return FormatRelativeTime(time);
		}
		DateTimeOffset local = time.ToLocalTime();
		CultureInfo culture = CultureInfo.CurrentCulture;
		string clock = global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(local, global::Glimbar.Core.Formatting.TimeFormatSetting.TimeFormatMode, culture);
		double days = (DateTimeOffset.Now.Date - local.Date).TotalDays;
		if (days < 1.0)
		{
			return clock;
		}
		if (!(days < 7.0))
		{
			return local.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture);
		}
		return culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek) + " " + clock;
	}
}
