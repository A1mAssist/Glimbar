using System;
using System.Globalization;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawNoticeIcon(SKCanvas canvas, SKRect bounds, NotificationItem item, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		SKImage? icon = item.Icon;
		if (icon != null)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(8f)), _fillPaint);
			canvas.Save();
			canvas.ClipRoundRect(new SKRoundRect(SKRect.Inflate(bounds, -3f, -3f), ScaleByPanelFactor(6f)), SKClipOperation.Intersect, antialias: true);
			canvas.DrawImage(icon, GetAspectFillRect(icon, SKRect.Inflate(bounds, -3f, -3f)), _mipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
			canvas.Restore();
			return;
		}
		SKColor color = NoticeIconPalette[(uint)GetPaletteSeed(item.AppName) % (uint)NoticeIconPalette.Length];
		using (SKShader shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Right, bounds.Bottom), new SKColor[2]
		{
			color.WithAlpha(alpha),
			BlendColor(color, SKColors.Black, 0.35f).WithAlpha(alpha)
		}, SKShaderTileMode.Clamp))
		{
			_fillPaint.Color = SKColors.White;
			_fillPaint.Shader = shader;
			canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(8f)), _fillPaint);
			_fillPaint.Shader = null;
		}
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
		LucideIcon? lucideIcon = glyph switch
		{
			NoticeGlyph.Files => LucideIcon.Folder,
			NoticeGlyph.Phone => LucideIcon.Smartphone,
			NoticeGlyph.Message => LucideIcon.Message,
			NoticeGlyph.Script => LucideIcon.Terminal,
			NoticeGlyph.Media => LucideIcon.Video,
			NoticeGlyph.Chart => LucideIcon.TrendingUp,
			NoticeGlyph.Audio => LucideIcon.Volume,
			NoticeGlyph.Power => LucideIcon.Zap,
			NoticeGlyph.Colour => LucideIcon.Palette,
			NoticeGlyph.Reminder => LucideIcon.Bell,
			NoticeGlyph.Camera => LucideIcon.Camera,
			NoticeGlyph.Download => LucideIcon.Download,
			NoticeGlyph.Web => LucideIcon.Globe,
			NoticeGlyph.Warning => LucideIcon.AlertTriangle,
			_ => null,
		};
		if (lucideIcon is LucideIcon icon)
		{
			IconPainter.DrawCenteredIcon(canvas, icon, x, y, size, color);
		}
	}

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
