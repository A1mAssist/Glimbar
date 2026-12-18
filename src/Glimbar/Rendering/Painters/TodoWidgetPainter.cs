using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class TodoWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras, SKPoint? pointer,
		DesktopView? desktopView)
	{
		byte alpha = (byte)(255f * opacity);
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		IReadOnlyList<TodoItem> todos = TodoListOperations.SortDoneLast(extras.Todos ?? Array.Empty<TodoItem>());
		int pendingCount = todos.Count(todo => !todo.Done);
		SKRect addBounds = SKRect.Create(right - 20f, bounds.Top + 6f, 20f, 20f);
		string countText = ((pendingCount > 0) ? pendingCount.ToString() : "");
		float countWidth = ((countText.Length > 0) ? (MeasureTextWidth(_captionFont, countText) + 6f) : 0f);
		string title = EllipsizeText(GlimbarLocalization.Translate("To do"), _captionFont, addBounds.Left - 8f - 20f - 6f - countWidth - left);
		float titleWidth = MeasureTextWidth(_captionFont, title);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, title, left, bounds.Top + 19f, SKTextAlign.Left, _captionFont, _textPaint);
		if (countText.Length > 0)
		{
			_textPaint.Color = GetAccentColor().WithAlpha(alpha);
			DrawText(canvas, countText, left + titleWidth + 6f, bounds.Top + 19f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		float listButtonMinLeft = left + titleWidth + countWidth + 6f;
		float addHoverAlpha = GetHitAlpha(IslandHit.TodoAdd, IsPointInRect(pointer, addBounds));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 24f * addHoverAlpha) * opacity));
		canvas.DrawCircle(addBounds.MidX, addBounds.MidY, 10f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Plus, addBounds.MidX, addBounds.MidY, 12f, GetForegroundColor().WithAlpha((byte)(208f * opacity)));
		RegisterHit(IslandHit.TodoAdd, SKRect.Inflate(addBounds, 4f, 4f));
		bool isDesktop = desktopView.HasValue;
		int visibleRows = (isDesktop ? WidgetRowMetrics.ClampRowCount(todos.Count) : 2);
		int firstVisible = desktopView is { } view ? WidgetRowMetrics.ClampOffset(view.TodoFirst, todos.Count, visibleRows) : 0;
		if (todos.Count > 0)
		{
			DrawTodoListButton(canvas, addBounds, (!isDesktop) ? (todos.Count - visibleRows) : 0, opacity, pointer, listButtonMinLeft);
		}
		if (todos.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Nothing to do. + adds one."), _captionFont, right - left), left, bounds.Top + 48f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		if (isDesktop && todos.Count > visibleRows)
		{
			right -= 8f;
			DrawTodoScrollbar(canvas, bounds, firstVisible, todos.Count, visibleRows, opacity, pointer);
		}
		for (int row = 0; row < Math.Min(visibleRows, todos.Count - firstVisible); row++)
		{
			int todoIndex = firstVisible + row;
			TodoItem todo = todos[todoIndex];
			float rowCenterY = bounds.Top + 38f + (float)row * 18f;
			SKRect rowBounds = new SKRect(left - 4f, rowCenterY - 9f, right + 4f, rowCenterY + 9f);
			float toggleHoverAlpha = GetHitAlpha(IslandHit.TodoToggle, IsPointInRect(pointer, rowBounds), todoIndex);
			_hairlineStrokePaint.StrokeWidth = 1.4f;
			_hairlineStrokePaint.Color = (todo.Done ? GetAccentColor() : GetForegroundColor()).WithAlpha((byte)((todo.Done ? 255f : (144f + 80f * toggleHoverAlpha)) * opacity));
			canvas.DrawCircle(left + 6f, rowCenterY, 5.5f, _hairlineStrokePaint);
			if (todo.Done)
			{
				_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
				canvas.DrawCircle(left + 6f, rowCenterY, 5.5f, _fillPaint);
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, left + 6f, rowCenterY, 8f, Theme.OnAccent.WithAlpha(alpha));
			}
			_textPaint.Color = (todo.Done ? GetMutedTextColor(112, opacity) : GetForegroundColor().WithAlpha((byte)(230f * opacity)));
			string todoText = EllipsizeText(todo.Text, _captionFont, right - left - 18f);
			DrawText(canvas, todoText, left + 17f, rowCenterY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			if (todo.Done)
			{
				_fillPaint.Color = GetMutedTextColor(112, opacity);
				canvas.DrawRect(SKRect.Create(left + 17f, rowCenterY, MeasureTextWidth(_captionFont, todoText), 1f), _fillPaint);
			}
			RegisterHit(IslandHit.TodoToggle, rowBounds, todoIndex);
		}
	}

	private void DrawTodoListButton(SKCanvas canvas, SKRect bounds, int remaining, float opacity, SKPoint? pointer, float minLeft)
	{
		string buttonLabel = remaining <= 0 ? GlimbarLocalization.Translate("All") : $"+{remaining}";
		float labeledWidth = MeasureTextWidth(_captionFont, buttonLabel) + 24f;
		bool showLabel = bounds.Left - 8f - labeledWidth >= minLeft;
		float buttonWidth = (showLabel ? labeledWidth : 20f);
		SKRect buttonBounds = SKRect.Create(bounds.Left - 8f - buttonWidth, bounds.Top, buttonWidth, bounds.Height);
		float hoverAlpha = GetHitAlpha(IslandHit.TodoAdd, IsPointInRect(pointer, buttonBounds), 1);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 24f * hoverAlpha) * opacity));
		DrawRoundRect(canvas, buttonBounds, buttonBounds.Height / 2f, _fillPaint);
		if (showLabel)
		{
			_textPaint.Color = ((remaining > 0) ? GetAccentColor() : GetForegroundColor()).WithAlpha((byte)(224f * opacity));
			DrawText(canvas, buttonLabel, buttonBounds.Left + 9f, buttonBounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronDown, showLabel ? (buttonBounds.Right - 9f) : buttonBounds.MidX, buttonBounds.MidY, 10f, GetForegroundColor().WithAlpha((byte)(192f * opacity)));
		RegisterHit(IslandHit.TodoAdd, SKRect.Inflate(buttonBounds, 2f, 4f));
	}

	private void DrawTodoScrollbar(SKCanvas canvas, SKRect bounds, int firstVisible, int totalCount, int visibleCount, float opacity, SKPoint? pointer)
	{
		float top = bounds.Top + 38f - 8f;
		float bottom = bounds.Top + 38f + (float)(visibleCount - 1) * 18f + 8f;
		SKRect trackBounds = new SKRect(bounds.Right - 11f, top, bounds.Right - 7f, bottom);
		var (thumbOffset, thumbHeight) = WidgetRowMetrics.ComputeRowLayout(trackBounds.Height, firstVisible, totalCount, visibleCount);
		SKRect hitBounds = new SKRect(trackBounds.Left - 5f, trackBounds.Top, trackBounds.Right + 5f, trackBounds.Bottom);
		float hoverAlpha = GetHitAlpha(IslandHit.TodoScroll, IsPointInRect(pointer, hitBounds));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((18f + 12f * hoverAlpha) * opacity));
		DrawRoundRect(canvas, trackBounds, trackBounds.Width / 2f, _fillPaint);
		SKRect thumbBounds = new SKRect(trackBounds.Left, trackBounds.Top + thumbOffset, trackBounds.Right, trackBounds.Top + thumbOffset + thumbHeight);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((112f + 64f * hoverAlpha) * opacity));
		DrawRoundRect(canvas, thumbBounds, thumbBounds.Width / 2f, _fillPaint);
		RegisterHit(IslandHit.TodoScroll, hitBounds);
	}
}
