using System;
using System.Collections.Generic;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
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
		using var shape = new SKRoundRect(bounds, ScaleByPanelFactor(14));
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawRoundRect(shape, _fillPaint);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20 + 10 * hover) * opacity));
		canvas.DrawRoundRect(shape, _fillPaint);
		if (!visible.IsEmpty) RegisterHit(IslandHit.NoticeItem, visible, row.Index);

		canvas.Save();
		canvas.ClipRoundRect(shape, SKClipOperation.Intersect, antialias: true);
		var icon = SKRect.Create(bounds.Left + 8, bounds.Top + 8, 28, 28);
		DrawNoticeIcon(canvas, icon, entry.Item, opacity);
		if (CanOpenNotice(entry) && !visible.IsEmpty)
			DrawNoticeIconAction(canvas, icon, viewport, row.Index, opacity, pointer);
		if (entry.At > _noticesSeenThrough)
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

	private static bool CanOpenNotice(NoticeEntry entry) => entry.Action != null || entry.Item.Launch.CanOpen;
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
			if (MathF.Abs(height - target) > 0.25f) NeedsRedraw = true;
			else height = target;
		}
		_noticeHeights[entry] = height;
		return height;
	}
}
