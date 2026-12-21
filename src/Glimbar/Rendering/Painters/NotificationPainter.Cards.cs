using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Agents;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class NotificationPainter
{
	private static readonly SKColor[] NoticeIconPalette = new SKColor[8]
	{
		new SKColor(10, 132, byte.MaxValue),
		new SKColor(48, 209, 88),
		new SKColor(byte.MaxValue, 159, 10),
		new SKColor(191, 90, 242),
		new SKColor(byte.MaxValue, 55, 95),
		new SKColor(100, 210, byte.MaxValue),
		new SKColor(byte.MaxValue, 214, 10),
		new SKColor(94, 92, 230)
	};

	private void DrawNoticeCard(SKCanvas canvas, SKRect bounds, SKRect viewport, NoticeLayout layout, float opacity, SKPoint? pointer)
	{
		var entry = layout.Entry;
		var row = layout.Row;
		var visible = SKRect.Intersect(bounds, viewport);
		bool hovered = !visible.IsEmpty && IsPointInRect(pointer, visible);
		float hover = GetHitAlpha(IslandHit.NoticeItem, hovered, row.Index);
		if (row.More > 0)
		{
			_collapsedNoticeStacks.Add(entry);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(10 * opacity));
			canvas.DrawRoundRect(new SKRect(bounds.Left + 8, bounds.Bottom - 8, bounds.Right - 8, bounds.Bottom + 4),
				ScaleByPanelFactor(10), ScaleByPanelFactor(10), _fillPaint);
			if (row.More > 1)
				canvas.DrawRoundRect(new SKRect(bounds.Left + 16, bounds.Bottom - 6, bounds.Right - 16, bounds.Bottom + 7),
					ScaleByPanelFactor(9), ScaleByPanelFactor(9), _fillPaint);
		}

		byte alpha = (byte)(255 * opacity);
		float radius = ScaleByPanelFactor(14);
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20 + 10 * hover) * opacity));
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		if (!visible.IsEmpty) RegisterHit(IslandHit.NoticeItem, visible, row.Index);

		canvas.Save();
		ClipRoundRect(canvas, bounds, radius);
		var icon = SKRect.Create(bounds.Left + 8, bounds.Top + 8, 28, 28);
		DrawNoticeIcon(canvas, icon, entry.Item, opacity);
		if (CanOpenNotice(entry) && !visible.IsEmpty)
			DrawNoticeIconAction(canvas, icon, viewport, row.Index, opacity, pointer);
		if (!entry.Read && entry.At > _noticesSeenThrough)
		{
			_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
			canvas.DrawCircle(icon.Right - 1, icon.Top + 1, 5.5f, _fillPaint);
			_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
			canvas.DrawCircle(icon.Right - 1, icon.Top + 1, 3.8f, _fillPaint);
		}
		float right = bounds.Right - 10;
		_textPaint.Color = GetMutedTextColor(115, opacity);
		DrawText(canvas, FormatNoticeTime(entry.At), right, bounds.Top + 17, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		if (layout.Details is { } details)
			DrawNoticeDetails(canvas, bounds, bounds.Left + 46, details, entry, row.Index, opacity, pointer, viewport);
		else
			DrawNoticePreview(canvas, bounds, entry, row.More > 0, hover, opacity);
		canvas.Restore();

		if (row.More > 0 && layout.Details is null)
		{
			if (hover < 0.98f)
			{
				_textPaint.Color = GetAccentColor().WithAlpha((byte)(230 * (1 - hover) * opacity));
				DrawText(canvas, $"+{row.More}", right, bounds.Top + 32, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			}
			if (hovered || hover > 0.02f)
				DrawStackNavigation(canvas, bounds, viewport, row.Index, row.Position, row.More + 1, hover, opacity, pointer);
		}
		else if (hovered || hover > 0.02f)
		{
			var close = SKRect.Create(right - 18, bounds.Top + 21, 18, 18);
			DrawCloseIcon(canvas, close.MidX, close.MidY, 2.6f, GetForegroundColor().WithAlpha((byte)(176 * MathF.Max(hover, 0.4f) * opacity)));
			var hit = SKRect.Intersect(SKRect.Inflate(close, 3, 3), viewport);
			if (hovered && !hit.IsEmpty) RegisterHit(IslandHit.NoticeRemove, hit, row.Index);
		}
	}

	private void DrawNoticePreview(SKCanvas canvas, SKRect bounds, NoticeEntry entry, bool stacked, float hover, float opacity)
	{
		float left = bounds.Left + 46;
		var (titleWidth, bodyWidth) = GetNoticeTextWidths(entry, bounds.Width, stacked);
		var item = entry.Item;
		string title = GetNoticeTitle(item);
		string body = item.Lines == null ? item.Body.Replace('\n', ' ') : item.Body;
		if (body.Length == 0) body = item.AppName;
		string visibleTitle = EllipsizeText(title, _bodyFont, titleWidth);
		bool truncated = visibleTitle != title || EllipsizeText(body, _captionFont, bodyWidth) != body;
		if (truncated)
		{
			_truncatedNotices.Add(entry);
			bodyWidth -= 14;
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240 * opacity));
		DrawText(canvas, visibleTitle, left, bounds.Top + 18, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(body, _captionFont, bodyWidth), left, bounds.Top + 33, SKTextAlign.Left, _captionFont, _textPaint);
		if (truncated && hover > 0.02f)
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronDown, left + bodyWidth + 8, bounds.Top + 29, 12,
				GetForegroundColor().WithAlpha((byte)(160 * hover * opacity)));
	}

	private static bool CanOpenNotice(NoticeEntry entry) => entry.Action != null;

	private static string GetNoticeTitle(NotificationItem item) => item.Title.Length > 0 ? item.Title : item.AppName;

	private (float Title, float Body) GetNoticeTextWidths(NoticeEntry entry, float width, bool stacked)
	{
		float available = width - 46 - 10;
		return (available - MeasureTextWidth(_monoCaptionFont, FormatNoticeTime(entry.At)) - 10, available - (stacked ? 62 : 26));
	}

	private OpenNotice MeasureOpenNotice(NoticeEntry entry, float width, float height)
	{
		var widths = GetNoticeTextWidths(entry, width, false);
		var title = WrapTextLines(GetNoticeTitle(entry.Item), _bodyFont, widths.Title, 2);
		float reserved = 18 + 16 * (title.Count - 1) + 6 + 20 + 8;
		int limit = Math.Clamp((int)((height - reserved) / 15), 1, 6);
		var body = new List<string>(limit);
		foreach (string line in entry.Item.BodyLines)
		{
			if (body.Count == limit)
			{
				if (!body[^1].EndsWith('…')) body[^1] = EllipsizeText(body[^1] + "…", _captionFont, widths.Body);
				break;
			}
			body.AddRange(WrapTextLines(line, _captionFont, widths.Body, limit - body.Count));
		}
		return new OpenNotice(title, body, Math.Max(NoticeCardHeight, reserved + 15 * body.Count));
	}

	private float AnimateNoticeHeight(NoticeEntry entry, float target)
	{
		float height = target;
		if (!ReduceMotion && _noticeHeights.TryGetValue(entry, out float current))
		{
			height = EaseValueTowardsTarget(current, target, 16, _frameDeltaSeconds);
			if (MathF.Abs(height - target) > 0.25f) RequestRedraw();
			else height = target;
		}
		_noticeHeights[entry] = height;
		return height;
	}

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

	internal void ClearNoticeIconGradientShaders()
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
			canvas.DrawImage(icon, GetAspectFillRect(icon, SKRect.Inflate(bounds, -3f, -3f)), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
			canvas.Restore();
			return;
		}
		SKColor color = NoticeIconPalette[(uint)IslandPaintColors.PaletteSeed(item.AppName) % (uint)NoticeIconPalette.Length];
		SKShader shader = GetNoticeIconGradient(bounds, color.WithAlpha(alpha), IslandPaintColors.Blend(color, SKColors.Black, 0.35f).WithAlpha(alpha));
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
			_agents.DrawAgentBrandGlyph(canvas, agentKind, x, y, size, color);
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
