using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class RemindersPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	internal static readonly IReadOnlyList<int> QuickReminderMinutes = Array.AsReadOnly<int>([15, 60, -1]);

	internal string Subtitle { get; set; } = "";

	internal void DrawDial(SKCanvas canvas, float centerX, float centerY, float opacity, RemindersState reminders)
	{
		byte alpha = (byte)(255f * opacity);
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawCircle(centerX, centerY, 21f, _fillPaint);
		_fillPaint.Color = _subtleWhite.WithAlpha((byte)(31f * opacity));
		canvas.DrawCircle(centerX, centerY, 19.5f, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1.2f;
		_hairlineStrokePaint.Color = ((reminders.Items.Count > 0) ? GetAccentColor() : GetForegroundColor()).WithAlpha((byte)((float)((reminders.Items.Count > 0) ? 204 : 51) * opacity));
		canvas.DrawCircle(centerX, centerY, 19.5f, _hairlineStrokePaint);
		if (reminders.Items.Count == 0)
		{
			DrawReminderBell(canvas, centerX, centerY, opacity);
		}
		else
		{
			TimeSpan timeSpan = reminders.Items[0].EffectiveDue - reminders.Now;
			_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
			DrawText(canvas, global::Glimbar.Core.Widgets.Data.ReminderStore.FormatDuration(timeSpan), centerX, centerY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
			if (reminders.Items.Count > 1)
			{
				_textPaint.Color = GetMutedTextColor(204, opacity);
				DrawText(canvas, $"+{reminders.Items.Count - 1}", centerX, centerY + 15f, SKTextAlign.Center, _bodyFont, _textPaint);
			}
		}
		RegisterHit(IslandHit.RemindersOpen, SKRect.Create(centerX - 21f, centerY - 21f, 42f, 42f));
	}

	private void DrawReminderBell(SKCanvas canvas, float centerX, float centerY, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bell, centerX, centerY, 15f, GetForegroundColor().WithAlpha((byte)(204f * opacity)));
	}

	internal void DrawPanel(SKCanvas canvas, SKRect panelBounds, SKRect inset, float opacity, RemindersState reminders)
	{
		byte alpha = (byte)(255f * opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, GlimbarLocalization.Translate("Reminders"), inset.Left, inset.Top + 12f, SKTextAlign.Left, _titleFont, _textPaint);
		string closeLabel = GlimbarLocalization.Translate("Close");
		float closeWidth = MeasureTextWidth(_captionFont, closeLabel);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, closeLabel, inset.Right, inset.Top + 12f, SKTextAlign.Right, _captionFont, _textPaint);
		RegisterHit(IslandHit.RemindersClose, SKRect.Create(inset.Right - closeWidth - 10f, inset.Top, closeWidth + 20f, 20f));
		float listTop = inset.Top + 22f;
		float controlsTop = panelBounds.Bottom - 22f - 4f;
		int rowLimit = (int)((controlsTop - 6f - listTop) / 24f);
		if (reminders.Items.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Nothing to remember yet."), inset.MidX, listTop + 22f, SKTextAlign.Center, _bodyFont, _textPaint);
			DrawText(canvas, GlimbarLocalization.Translate("New reminder asks what it is about and when."), inset.MidX, listTop + 40f, SKTextAlign.Center, _bodyFont, _textPaint);
		}
		for (int index = 0; index < reminders.Items.Count && index < rowLimit; index++)
		{
			Reminder reminder = reminders.Items[index];
			SKRect rect = SKRect.Create(inset.Left, listTop + (float)index * 24f, inset.Width, 21f);
			_fillPaint.Color = _subtleWhite.WithAlpha((byte)(20f * opacity));
			DrawRoundRect(canvas, rect, ScaleByPanelFactor(8f), _fillPaint);
			string due = FormatDueTime(reminder.EffectiveDue, reminders.Now);
			float dueWidth = MeasureTextWidth(_captionFont, due);
			_textPaint.Color = ((reminder.EffectiveDue - reminders.Now < TimeSpan.FromMinutes(15L)) ? GetAccentColor() : GetForegroundColor()).WithAlpha(alpha);
			DrawText(canvas, due, rect.Left + 10f, rect.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			bool repeating = reminder.Repeat != ReminderRepeat.None;
			if (repeating)
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Refresh, rect.Left + dueWidth + 19f, rect.MidY, 10f, GetMutedTextColor(160, opacity));
			}
			float labelLeft = rect.Left + dueWidth + (repeating ? 31f : 18f);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
			DrawText(canvas, EllipsizeText(reminder.Text, _captionFont, rect.Right - 34f - labelLeft), labelLeft, rect.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			SKPoint checkCenter = new SKPoint(rect.Right - 16f, rect.MidY);
			_hairlineStrokePaint.StrokeWidth = 1.6f;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(180f * opacity));
			canvas.DrawLine(checkCenter.X - 4f, checkCenter.Y, checkCenter.X - 1f, checkCenter.Y + 3.2f, _hairlineStrokePaint);
			canvas.DrawLine(checkCenter.X - 1f, checkCenter.Y + 3.2f, checkCenter.X + 4.5f, checkCenter.Y - 3.5f, _hairlineStrokePaint);
			RegisterHit(IslandHit.ReminderDone, SKRect.Create(rect.Right - 30f, rect.Top, 30f, rect.Height), index);
		}
		string newLabel = GlimbarLocalization.Translate("New reminder");
		SKRect newButton = SKRect.Create(inset.Left, controlsTop, MeasureTextWidth(_captionFont, newLabel) + 26f, 22f);
		_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		DrawRoundRect(canvas, newButton, ScaleByPanelFactor(11f), _fillPaint);
		_textPaint.Color = Theme.OnAccent.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, newLabel, newButton.MidX, newButton.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(IslandHit.ReminderNew, newButton);
		float quickLeft = newButton.Right + 6f;
		for (int quickIndex = 0; quickIndex < QuickReminderMinutes.Count; quickIndex++)
		{
			string quickLabel = QuickReminderMinutes[quickIndex] switch
			{
				15 => GlimbarLocalization.Translate("+15 min"),
				60 => GlimbarLocalization.Translate("+1 hour"),
				_ => GlimbarLocalization.Translate("Tomorrow"),
			};
			float width = MeasureTextWidth(_captionFont, quickLabel) + 20f;
			SKRect quickButton = SKRect.Create(quickLeft, controlsTop, width, 22f);
			if (!(quickButton.Right > inset.Right))
			{
				_fillPaint.Color = _translucentWhite.WithAlpha((byte)(38f * opacity));
				DrawRoundRect(canvas, quickButton, ScaleByPanelFactor(11f), _fillPaint);
				_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
				DrawText(canvas, quickLabel, quickButton.MidX, quickButton.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
				RegisterHit(IslandHit.ReminderAdd, quickButton, quickIndex);
				quickLeft = quickButton.Right + 6f;
				continue;
			}
			break;
		}
	}

	internal void DrawHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		SKPoint? pointer = GetPanelPointer();
		SKRect rect = SKRect.Create(bounds.Left + 16f, bounds.MidY - 18f, 36f, 36f);
		_fillPaint.Color = GetAccentColor().WithAlpha((byte)(56f * opacity));
		DrawRoundRect(canvas, rect, ScaleByPanelFactor(11f), _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bell, rect.MidX, rect.MidY, 18f, GetAccentColor().WithAlpha(alpha));
		SKRect doneButton = DrawReminderActionButton(canvas, GlimbarLocalization.Translate("Done"), bounds.Right - 16f, bounds.MidY, IslandHit.ReminderDismiss, true, opacity, pointer);
		SKRect snoozeButton = DrawReminderActionButton(canvas, GlimbarLocalization.Translate("Snooze 10 min"), doneButton.Left - 6f, bounds.MidY, IslandHit.ReminderSnooze, false, opacity, pointer);
		float textLeft = rect.Right + 12f;
		float textWidth = snoozeButton.Left - 10f - textLeft;
		string[] lines = WrapPreviewText(hud.Message, _titleFont, textWidth, 2);
		float baseline = ((lines.Length > 1) ? (bounds.MidY - 12f) : (bounds.MidY - 3f));
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
		{
			DrawText(canvas, lines[lineIndex], textLeft, baseline + (float)lineIndex * 17f, SKTextAlign.Left, _titleFont, _textPaint);
		}
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText((Subtitle.Length > 0) ? Subtitle : GlimbarLocalization.Translate("Reminder"), _bodyFont, textWidth), textLeft, baseline + (float)(lines.Length - 1) * 17f + 18f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private SKRect DrawReminderActionButton(SKCanvas canvas, string label, float right, float centerY, IslandHit hit, bool primary, float opacity, SKPoint? pointer)
	{
		float width = MeasureTextWidth(_captionFont, label) + 24f;
		SKRect bounds = SKRect.Create(right - width, centerY - 14f, width, 28f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, bounds));
		_fillPaint.Color = (primary ? GetAccentColor().WithAlpha((byte)((224f + 31f * hover) * opacity)) : GetContrastColor().WithAlpha((byte)((28f + 24f * hover) * opacity)));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(bounds.Height / 2f), _fillPaint);
		_textPaint.Color = (primary ? Theme.OnAccent : GetForegroundColor()).WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label, bounds.MidX, bounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(hit, SKRect.Inflate(bounds, 2f, 6f));
		return bounds;
	}

	private static string FormatDueTime(DateTimeOffset dueAt, DateTimeOffset now)
	{
		TimeSpan timeSpan = dueAt - now;
		if (timeSpan < TimeSpan.FromHours(1))
		{
			return global::Glimbar.Core.Widgets.Data.ReminderStore.FormatDuration(timeSpan);
		}
		return global::Glimbar.Core.Formatting.TimeFormatSetting.FormatRelativeTime(dueAt.ToLocalTime(), now.ToLocalTime());
	}
}
