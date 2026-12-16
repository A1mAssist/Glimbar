using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawNoticeHeader(SKCanvas canvas, SKRect bounds, SKRect viewport, NoticeEntry entry, int index, int count, float opacity, SKPoint? pointer)
	{
		string label = GlimbarLocalization.Translate("Show less");
		float labelWidth = MeasureTextWidth(_captionFont, label);
		SKRect button = new SKRect(bounds.Right - 10f - labelWidth - 26f, bounds.Top, bounds.Right - 2f, bounds.Bottom);
		SKRect visible = SKRect.Intersect(button, viewport);
		float hover = GetHitAlpha(IslandHit.NoticeStackCollapse, !visible.IsEmpty && IsPointInRect(pointer, visible), index);
		float press = GetHitScale(IslandHit.NoticeStackCollapse, IsPressedHit(IslandHit.NoticeStackCollapse, pointer, button, index), index);
		_textPaint.Color = GetMutedTextColor(160, opacity);
		string app = ((entry.Item.AppName.Length > 0) ? entry.Item.AppName : GetNoticeTitle(entry.Item));
		DrawText(canvas, EllipsizeText($"{app} · {count}", _captionFont, button.Left - bounds.Left - 12f), bounds.Left + 6f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Save();
		float scale = 1f - 0.04f * press;
		canvas.Scale(scale, scale, button.MidX, button.MidY);
		if (hover > 0.02f)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * hover * opacity));
			canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(button, -1f, -1f), ScaleByPanelFactor(button.Height / 2f)), _fillPaint);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)((176f + 64f * hover) * opacity));
		DrawText(canvas, label, button.Right - 10f - 14f, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronUp, button.Right - 14f, bounds.MidY, 12f, GetForegroundColor().WithAlpha((byte)((144f + 80f * hover) * opacity)));
		canvas.Restore();
		if (!visible.IsEmpty)
		{
			RegisterHit(IslandHit.NoticeStackCollapse, visible, index);
		}
	}

	private void DrawStackNavigation(SKCanvas canvas, SKRect bounds, SKRect viewport, int index, int position, int count, float hover, float opacity, SKPoint? pointer)
	{
		float right = bounds.Right - 10f;
		float centerY = bounds.Top + 29f;
		string label = $"{position + 1}/{count}";
		float width = MeasureTextWidth(_monoCaptionFont, label);
		SKRect next = SKRect.Create(right - 16f, centerY - 9f, 18f, 18f);
		SKRect previous = SKRect.Create(next.Left - width - 6f - 18f, centerY - 9f, 18f, 18f);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(184f * hover * opacity));
		DrawText(canvas, label, next.Left - 3f, centerY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		(SKRect, IslandHit, GlimbarIcon)[] buttons = new (SKRect, IslandHit, GlimbarIcon)[2]
		{
			(previous, IslandHit.NoticeStackPrevious, GlimbarIcon.ChevronLeft),
			(next, IslandHit.NoticeStackNext, GlimbarIcon.ChevronRight)
		};
		foreach (var (button, action, icon) in buttons)
		{
			SKRect visible = SKRect.Intersect(SKRect.Inflate(button, 2f, 3f), viewport);
			float buttonHover = GetHitAlpha(action, !visible.IsEmpty && IsPointInRect(pointer, visible), index);
			float press = GetHitScale(action, IsPressedHit(action, pointer, visible, index), index);
			if (buttonHover > 0.02f)
			{
				_fillPaint.Color = GetContrastColor().WithAlpha((byte)(26f * buttonHover * opacity));
				canvas.DrawOval(SKRect.Inflate(button, -1f + press, -1f + press), _fillPaint);
			}
			IconPainter.DrawCenteredIcon(canvas, icon, button.MidX, button.MidY, 13f - press, GetForegroundColor().WithAlpha((byte)((144f + 96f * buttonHover) * hover * opacity)));
			if (!visible.IsEmpty)
			{
				RegisterHit(action, visible, index);
			}
		}
	}

	private void DrawNoticeIconAction(SKCanvas canvas, SKRect bounds, SKRect viewport, int index, float opacity, SKPoint? pointer)
	{
		SKRect hit = SKRect.Intersect(SKRect.Inflate(bounds, 3f, 3f), viewport);
		float hover = GetHitAlpha(IslandHit.NoticeIcon, !hit.IsEmpty && IsPointInRect(pointer, hit), index);
		if (hover > 0.02f)
		{
			float press = GetHitScale(IslandHit.NoticeIcon, IsPressedHit(IslandHit.NoticeIcon, pointer, hit, index), index);
			_fillPaint.Color = SKColors.Black.WithAlpha((byte)((128f + 32f * press) * hover * opacity));
			canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(8f)), _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ExternalLink, bounds.MidX, bounds.MidY, 14f - press, GetForegroundColor().WithAlpha((byte)(240f * hover * opacity)));
		}
		if (!hit.IsEmpty)
		{
			RegisterHit(IslandHit.NoticeIcon, hit, index);
		}
	}

	private void DrawNoticeDetails(SKCanvas canvas, SKRect bounds, float left, OpenNotice details, NoticeEntry entry, int index, float opacity, SKPoint? pointer, SKRect viewport)
	{
		float baseline = bounds.Top + 18f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		foreach (string titleLine in details.Title)
		{
			DrawText(canvas, titleLine, left, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
			baseline += 16f;
		}
		baseline += -1f;
		_textPaint.Color = GetMutedTextColor(184, opacity);
		foreach (string bodyLine in details.Body)
		{
			DrawText(canvas, bodyLine, left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			baseline += 15f;
		}
		SKRect footer = SKRect.Create(left, bounds.Top + details.Height - 8f - 20f, bounds.Right - 10f - left, 20f);
		bool canOpen = CanOpenNotice(entry);
		float buttonWidth = 0f;
		if (canOpen)
		{
			string label = GlimbarLocalization.Translate("Open");
			buttonWidth = MeasureTextWidth(_captionFont, label) + 20f;
			SKRect button = new SKRect(footer.Right - buttonWidth, footer.Top, footer.Right, footer.Bottom);
			SKRect visible = SKRect.Intersect(button, viewport);
			float hover = GetHitAlpha(IslandHit.NoticeOpen, !visible.IsEmpty && IsPointInRect(pointer, visible), index);
			float press = GetHitScale(IslandHit.NoticeOpen, IsPressedHit(IslandHit.NoticeOpen, pointer, button, index), index);
			canvas.Save();
			float scale = 1f - 0.04f * press;
			canvas.Scale(scale, scale, button.MidX, button.MidY);
			_fillPaint.Color = BlendColor(Theme.Pill, GetContrastColor(), 0.16f + 0.08f * hover).WithAlpha((byte)(255f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(button, ScaleByPanelFactor(button.Height / 2f)), _fillPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, label, button.MidX, button.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
			canvas.Restore();
			if (!visible.IsEmpty)
			{
				RegisterHit(IslandHit.NoticeOpen, visible, index);
			}
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronUp, footer.Right - buttonWidth - (canOpen ? 14f : 6f), footer.MidY, 12f, GetForegroundColor().WithAlpha((byte)(128f * opacity)));
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, EllipsizeText(entry.Item.AppName, _captionFont, footer.Width - buttonWidth - 30f), left, footer.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}
}
