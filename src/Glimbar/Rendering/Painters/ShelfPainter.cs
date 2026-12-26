using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class ShelfPainter(IIslandPaintContext context, ScrollingPainter scrolling) : IslandPainterBase(context)
{
	private readonly ScrollingPainter _scrolling = scrolling;
	private static readonly SKPath ShelfDocumentPath = CreateShelfPlaceholderPath(
		new SKPoint[] { new(-14f, -20f), new(6f, -20f), new(14f, -12f), new(14f, 18f), new(-14f, 18f) });
	private static readonly SKPath ShelfFolderPath = CreateShelfPlaceholderPath(
		new SKPoint[] { new(-17f, -12f), new(-5f, -12f), new(-1f, -8f), new(17f, -8f), new(17f, 14f), new(-17f, 14f) });
	private SKPathEffect? _shelfEmptyDashEffect;
	private SKPathEffect? _shelfDropDashEffect;
	private readonly List<(IslandHit Kind, SKRect Rect, int Index)> _shelfHitRegions = new();
	private float _shelfScrollOffset = float.NaN;

	internal bool ShareSheetAvailable { get; set; }

	internal int VisibleShelfSlots { get; private set; } = 4;

	internal void DrawPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKPoint? pointer = GetPanelPointer();
		SKRect panelBounds = new SKRect(bounds.Left + 16f, bounds.Top + 28f - 2f, bounds.Right - 16f, bounds.Bottom - 12f);
		IReadOnlyList<ShelfItem> items = content.Shelf;
		ShelfSelection selection = content.ShelfSelect ?? global::Glimbar.Core.Widgets.Data.ShelfSelection.Empty;
		float toolbarCenterY = panelBounds.Top + 11f;
		if (selection.Active)
		{
			DrawShelfSelectionToolbar(canvas, panelBounds, toolbarCenterY, items, selection, opacity, pointer);
		}
		else
		{
			DrawShelfToolbar(canvas, panelBounds, toolbarCenterY, items, content, opacity, pointer);
		}
		SKRect stripBounds = new SKRect(panelBounds.Left, panelBounds.Top + 22f + 8f, panelBounds.Right, panelBounds.Bottom);
		if (items.Count == 0)
		{
			DrawShelfEmptyState(canvas, stripBounds, opacity, content.ShelfDragOver);
			return;
		}
		float slotStride = 76f;
		VisibleShelfSlots = Math.Max(1, (int)((stripBounds.Width + 12f) / slotStride));
		int maxScroll = Math.Max(0, items.Count - VisibleShelfSlots);
		float scrollSlots = Math.Clamp(content.ShelfScroll, 0f, maxScroll);
		float scrollOffset = AnimateScrollOffset(ref _shelfScrollOffset, scrollSlots * slotStride);
		bool canScrollRight = maxScroll * slotStride - scrollOffset > 1f;
		SKRect clipBounds = new SKRect(stripBounds.Left - 4f, stripBounds.Top - 8f, stripBounds.Right + 4f, stripBounds.Bottom + 2f);
		bool fadeEdges = scrollOffset > 1f || canScrollRight;
		canvas.Save();
		canvas.ClipRect(clipBounds);
		if (fadeEdges)
			canvas.SaveLayer(clipBounds, null);
		_shelfHitRegions.Clear();
		for (int itemIndex = 0; itemIndex < items.Count; itemIndex++)
		{
			float itemLeft = stripBounds.Left + 4f + (float)itemIndex * slotStride - scrollOffset;
			if (!(itemLeft > stripBounds.Right) && !(itemLeft + 64f < stripBounds.Left))
			{
				SKRect itemBounds = SKRect.Create(itemLeft, stripBounds.Top + 2f, 64f, stripBounds.Height - 2f);
				DrawShelfItem(canvas, itemBounds, clipBounds, items[itemIndex], itemIndex, opacity, pointer, content.ShelfThumbnail, selection.Active ? new bool?(selection.Contains(items[itemIndex].Path)) : ((bool?)null));
			}
		}
		foreach (var (kind, hitBounds, index) in _shelfHitRegions)
		{
			RegisterHit(kind, hitBounds, index);
		}
		if (content.ShelfDragOver)
		{
			float dropTargetLeft = stripBounds.Left + 4f + (float)items.Count * slotStride - scrollOffset;
			DrawShelfDropTarget(canvas, SKRect.Create(dropTargetLeft, stripBounds.Top + 2f, 64f, 64f), opacity);
		}
		if (fadeEdges)
		{
			_scrolling.ApplyHorizontalEdgeFade(canvas, clipBounds, scrollOffset > 1f, canScrollRight);
			canvas.Restore();
		}
		canvas.Restore();
		_scrolling.DrawStripNavigation(canvas, new SKRect(stripBounds.Left, stripBounds.Top, stripBounds.Right, stripBounds.Top + 64f), scrollOffset > 1f, canScrollRight, opacity, pointer);
		if (content.ShelfDragOver)
		{
			float dragPulse = (ReduceMotion ? 1f : (0.6f + 0.4f * MathF.Sin((float)_animationClock * 5.2f)));
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetAccentColor().WithAlpha((byte)(224f * dragPulse * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(stripBounds, 4f, 2f), ScaleByPanelFactor(16f), _hairlineStrokePaint);
			RequestAnimationFrameIfMotionEnabled("DrawShelf");
		}
	}

	private void DrawShelfToolbar(SKCanvas canvas, SKRect bounds, float centerY, IReadOnlyList<ShelfItem> items, PanelContent content, float opacity, SKPoint? pointer)
	{
		float titleLeft = bounds.Left + 2f;
		float baseline = centerY + 5f;
		string title = GlimbarLocalization.Translate("Shelf");
		string fileCountLabel;
		if (items.Count != 0)
		{
			fileCountLabel = ((items.Count == 1) ? GlimbarLocalization.Translate("1 file") : GlimbarLocalization.TranslateFormat("{0} files", items.Count));
		}
		else
		{
			fileCountLabel = "";
		}
		DrawShelfTitle(canvas, titleLeft, baseline, title, fileCountLabel, opacity);
		float buttonRight = bounds.Right;
		if (items.Any(item => !item.IsPinned))
		{
			buttonRight = Context.DrawIconButton(canvas, buttonRight - 24f, centerY, GlimbarIcon.Trash, IslandHit.ShelfClear, opacity, pointer) - 2f;
		}
		if (items.Count > 0 && ShareSheetAvailable)
		{
			buttonRight = Context.DrawIconButton(canvas, buttonRight - 24f, centerY, GlimbarIcon.Upload, IslandHit.ShelfShare, opacity, pointer) - 2f;
		}
		if (items.Count > 1)
		{
			buttonRight = Context.DrawIconButton(canvas, buttonRight - 24f, centerY, GlimbarIcon.ListChecks, IslandHit.ShelfSelect, opacity, pointer) - 2f;
		}
		if (content.PhoneTabAvailable)
		{
			bool receivingFromPhone = content.Phone.Active && content.Phone.Receiving;
			buttonRight = Context.DrawIconButton(canvas, buttonRight - 24f, centerY, GlimbarIcon.Download, IslandHit.ShelfFromPhone, opacity, pointer, receivingFromPhone) - 6f;
			string sendLabel = GlimbarLocalization.Translate("Send to phone");
			Context.DrawActionButton(canvas, buttonRight - (MeasureTextWidth(_captionFont, sendLabel) + 38f), centerY, sendLabel, GlimbarIcon.Smartphone, !receivingFromPhone, IslandHit.ShelfToPhone, opacity, pointer);
		}
	}

	private void DrawShelfSelectionToolbar(SKCanvas canvas, SKRect bounds, float centerY, IReadOnlyList<ShelfItem> items, ShelfSelection selection, float opacity, SKPoint? pointer)
	{
		int selectedCount = Enumerable.Count(items, (ShelfItem shelfItem) => selection.Contains(shelfItem.Path));
		string doneLabel = GlimbarLocalization.Translate("Done");
		float buttonLeft = bounds.Right - (MeasureTextWidth(_captionFont, doneLabel) + 22f);
		Context.DrawActionButton(canvas, buttonLeft, centerY, doneLabel, null, true, IslandHit.ShelfSelect, opacity, pointer);
		string toggleAllLabel = ((selectedCount == items.Count) ? GlimbarLocalization.Translate("None") : GlimbarLocalization.Translate("All"));
		buttonLeft -= MeasureTextWidth(_captionFont, toggleAllLabel) + 22f + 6f;
		Context.DrawActionButton(canvas, buttonLeft, centerY, toggleAllLabel, null, false, IslandHit.ShelfSelectAll, opacity, pointer);
		buttonLeft -= 4f;
		if (selectedCount > 0)
		{
			buttonLeft = Context.DrawIconButton(canvas, buttonLeft - 24f, centerY, GlimbarIcon.Trash, IslandHit.ShelfClear, opacity, pointer) - 2f;
			if (ShareSheetAvailable)
			{
				buttonLeft = Context.DrawIconButton(canvas, buttonLeft - 24f, centerY, GlimbarIcon.Upload, IslandHit.ShelfShare, opacity, pointer) - 2f;
			}
		}
		string title = GlimbarLocalization.Translate("Shelf");
		float subtitleLeft = bounds.Left + 2f + MeasureTextWidth(_bodyFont, title) + 6f + MeasureTextWidth(_captionFont, "· ");
		string selectionLabel = ((selectedCount == 0) ? GlimbarLocalization.Translate("Click files to select") : GlimbarLocalization.TranslateFormat("{0} selected", selectedCount));
		DrawShelfTitle(canvas, bounds.Left + 2f, centerY + 5f, title, EllipsizeText(selectionLabel, _captionFont, MathF.Max(0f, buttonLeft - 8f - subtitleLeft)), opacity);
	}

	private void DrawShelfEmptyState(SKCanvas canvas, SKRect bounds, float opacity, bool dragActive)
	{
		SKRect dropBounds = SKRect.Inflate(bounds, -2f, -2f);
		SKColor outlineColor = (dragActive ? GetAccentColor() : GetForegroundColor());
		bool animateDash = dragActive && !ReduceMotion;
		SKPathEffect? animatedEffect = animateDash
			? SKPathEffect.CreateDash([6f, 5f], (float)(_animationClock * 14.0 % 11.0))
			: null;
		try
		{
			_hairlineStrokePaint.StrokeWidth = 1.4f;
			_hairlineStrokePaint.PathEffect = animatedEffect ?? (_shelfEmptyDashEffect ??= SKPathEffect.CreateDash([6f, 5f], 0f));
			_hairlineStrokePaint.Color = outlineColor.WithAlpha((byte)((float)(dragActive ? 240 : 64) * opacity));
			DrawRoundRect(canvas, dropBounds, ScaleByPanelFactor(16f), _hairlineStrokePaint);
			_hairlineStrokePaint.PathEffect = null;
		}
		finally
		{
			_hairlineStrokePaint.PathEffect = null;
			animatedEffect?.Dispose();
		}
		if (dragActive)
		{
			_fillPaint.Color = GetAccentColor().WithAlpha((byte)(20f * opacity));
			DrawRoundRect(canvas, dropBounds, ScaleByPanelFactor(16f), _fillPaint);
			RequestAnimationFrameIfMotionEnabled("DrawShelfEmpty");
		}
		float stackCenterX = dropBounds.Left + 70f;
		float stackCenterY = dropBounds.MidY + 2f;
		byte iconAlpha = (byte)((float)(dragActive ? 96 : 42) * opacity);
		DrawShelfPlaceholderIcon(canvas, stackCenterX - 26f, stackCenterY, -12f, iconAlpha, 0);
		DrawShelfPlaceholderIcon(canvas, stackCenterX, stackCenterY - 2f, 0f, iconAlpha, 1);
		DrawShelfPlaceholderIcon(canvas, stackCenterX + 26f, stackCenterY, 12f, iconAlpha, 2);
		float bounceOffset = (ReduceMotion ? 0f : (3f * MathF.Sin((float)_animationClock * 3f)));
		if (!ReduceMotion)
		{
			RequestAnimationFrameIfMotionEnabled("DrawShelfEmpty");
		}
		float messageLeft = dropBounds.Left + 128f;
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Download, messageLeft + 10f, dropBounds.MidY - 16f + bounceOffset, 18f, outlineColor.WithAlpha((byte)((float)(dragActive ? 255 : 160) * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, dragActive ? GlimbarLocalization.Translate("Drop to keep it here") : GlimbarLocalization.Translate("Drop files here"), messageLeft, dropBounds.MidY + 8f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("They wait here until you need them"), _captionFont, dropBounds.Right - 10f - messageLeft), messageLeft, dropBounds.MidY + 23f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawShelfTitle(SKCanvas canvas, float left, float baseline, string title, string subtitle, float opacity)
	{
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, title, left, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
		if (subtitle.Length != 0)
		{
			_textPaint.Color = GetMutedTextColor(115, opacity);
			DrawText(canvas, "· " + subtitle, left + MeasureTextWidth(_bodyFont, title) + 6f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private void DrawShelfPlaceholderIcon(SKCanvas canvas, float centerX, float centerY, float rotationDegrees, byte alpha, int variant)
	{
		canvas.Save();
		canvas.RotateDegrees(rotationDegrees, centerX, centerY);
		canvas.Translate(centerX, centerY);
		_hairlineStrokePaint.StrokeWidth = 1.2f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha(alpha);
		switch (variant)
		{
			case 0:
				canvas.DrawRoundRect(SKRect.Create(-16f, -20f, 32f, 38f), 3f, 3f, _hairlineStrokePaint);
				canvas.DrawRect(SKRect.Create(-12f, -16f, 24f, 24f), _hairlineStrokePaint);
				break;
			case 1:
				canvas.DrawPath(ShelfDocumentPath, _hairlineStrokePaint);
				break;
			default:
				canvas.DrawPath(ShelfFolderPath, _hairlineStrokePaint);
				break;
		}
		canvas.Restore();
	}

	private static SKPath CreateShelfPlaceholderPath(ReadOnlySpan<SKPoint> points)
	{
		using var builder = new SKPathBuilder();
		builder.MoveTo(points[0]);
		for (int index = 1; index < points.Length; index++)
			builder.LineTo(points[index]);
		builder.Close();
		return builder.Detach();
	}

	private void DrawShelfDropTarget(SKCanvas canvas, SKRect bounds, float opacity)
	{
		SKPathEffect? animatedEffect = ReduceMotion ? null : SKPathEffect.CreateDash([5f, 4f], (float)(_animationClock * 14.0 % 9.0));
		_fillPaint.Color = GetAccentColor().WithAlpha((byte)(26f * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(12f), _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1.4f;
		try
		{
			_hairlineStrokePaint.PathEffect = animatedEffect ?? (_shelfDropDashEffect ??= SKPathEffect.CreateDash([5f, 4f], 0f));
			_hairlineStrokePaint.Color = GetAccentColor().WithAlpha((byte)(224f * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(bounds, -0.7f, -0.7f), ScaleByPanelFactor(11.3f), _hairlineStrokePaint);
		}
		finally
		{
			_hairlineStrokePaint.PathEffect = null;
			animatedEffect?.Dispose();
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Plus, bounds.MidX, bounds.MidY, 18f, GetAccentColor().WithAlpha((byte)(255f * opacity)));
	}

	private void DrawShelfItem(SKCanvas canvas, SKRect bounds, SKRect viewport, ShelfItem shelfItem, int index, float opacity, SKPoint? pointer, Func<string, SKImage?>? thumbnail, bool? selected = null)
	{
		SKRect previewBounds = SKRect.Create(bounds.Left, bounds.Top, 64f, 64f);
		bool selectionMode = selected.HasValue;
		SKRect removeHitBounds = ToCanvasRect(global::Glimbar.Core.Widgets.Data.ShelfInset.OffsetSeatRect(previewBounds.Right, previewBounds.Top, new ShelfRect(viewport.Left, viewport.Top, viewport.Right, viewport.Bottom)));
		bool removeHovered = !selectionMode && IsPointInRect(pointer, removeHitBounds);
		var pinBounds = SKRect.Intersect(viewport, SKRect.Create(previewBounds.Left, previewBounds.Top - 9f, 23f, 26f));
		bool pinHovered = !selectionMode && IsPointInRect(pointer, pinBounds);
		SKRect visible = SKRect.Intersect(bounds, viewport);
		bool itemHovered = removeHovered || pinHovered || IsPointInRect(pointer, visible);
		float hoverAlpha = GetHitAlpha(IslandHit.ShelfItem, itemHovered, index);
		float pressAmount = GetHitScale(IslandHit.ShelfItem, IsPressedHit(IslandHit.ShelfItem, pointer, bounds, index), index);
		RegisterHit(IslandHit.ShelfItem, visible, index);
		float previewScale = 1f + 0.05f * hoverAlpha - 0.05f * pressAmount;
		if (selected == true)
		{
			SKRect selectionBounds = SKRect.Inflate(previewBounds, 3f, 3f);
			_fillPaint.Color = GetAccentColor().WithAlpha((byte)(46f * opacity));
			DrawRoundRect(canvas, selectionBounds, ScaleByPanelFactor(12f), _fillPaint);
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetAccentColor().WithAlpha((byte)(208f * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(selectionBounds, -0.75f, -0.75f), ScaleByPanelFactor(11.25f), _hairlineStrokePaint);
		}
		canvas.Save();
		canvas.Translate(0f, -3f * hoverAlpha);
		canvas.Scale(previewScale, previewScale, previewBounds.MidX, previewBounds.MidY);
		SKImage? previewImage = shelfItem.IsDirectory || shelfItem.IsMissing ? null : thumbnail?.Invoke(shelfItem.Path);
		GlimbarIcon fileIcon = IslandFileTypeStyles.GetIcon(shelfItem);
		if (shelfItem.IsMissing)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.AlertTriangle, previewBounds.MidX, previewBounds.MidY - 6f,
				24f, _warningOrange.WithAlpha((byte)(255f * opacity)));
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(220f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Missing"), previewBounds.MidX, previewBounds.Bottom - 10f,
				SKTextAlign.Center, _captionFont, _textPaint);
		}
		else if (shelfItem.IsDirectory)
		{
			DrawShelfFolderPreview(canvas, previewBounds, opacity, hoverAlpha);
		}
		else if (fileIcon == GlimbarIcon.Image && previewImage != null)
		{
			DrawShelfImagePreview(canvas, previewBounds, previewImage, opacity, hoverAlpha);
		}
		else
		{
			switch (fileIcon)
			{
				case GlimbarIcon.Video:
					DrawShelfVideoPreview(canvas, previewBounds, previewImage, opacity, hoverAlpha);
					break;
				case GlimbarIcon.Music:
					DrawShelfAudioPreview(canvas, previewBounds, shelfItem, opacity, hoverAlpha);
					break;
				default:
					DrawShelfDocumentPreview(canvas, previewBounds, shelfItem, previewImage, opacity, hoverAlpha);
					break;
			}
		}
		canvas.Restore();
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)((200f + 55f * hoverAlpha) * opacity));
		DrawText(canvas, EllipsizeFileName(shelfItem.Name, _captionFont, bounds.Width + 6f), bounds.MidX, previewBounds.Bottom + 15f, SKTextAlign.Center, _captionFont, _textPaint);
		if (!selectionMode && (shelfItem.IsPinned || itemHovered || hoverAlpha > 0.02f))
		{
			float x = previewBounds.Left + 11f, y = previewBounds.Top + 6f - 3f * hoverAlpha;
			float alpha = opacity * (shelfItem.IsPinned ? 1f : Math.Max(0.5f, hoverAlpha));
			_fillPaint.Color = Theme.Pill.WithAlpha((byte)(255f * alpha));
			canvas.DrawCircle(x, y, 11f, _fillPaint);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)((pinHovered ? 96f : 51f) * alpha));
			canvas.DrawCircle(x, y, 9.5f, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pin, x, y, 12f,
				(shelfItem.IsPinned ? _pinOrange : GetForegroundColor()).WithAlpha((byte)(255f * alpha)), shelfItem.IsPinned);
			_shelfHitRegions.Add((IslandHit.ShelfPin, pinBounds, index));
		}
		if (selectionMode)
		{
			DrawShelfSelectionBadge(canvas, new SKPoint(previewBounds.Left + 5f, previewBounds.Top + 5f), selected == true, hoverAlpha, opacity);
		}
		else if (itemHovered || hoverAlpha > 0.02f)
		{
			SKRect removeBounds = ToCanvasRect(global::Glimbar.Core.Widgets.Data.ShelfInset.GetSeatRect(previewBounds.Right, previewBounds.Top, hoverAlpha));
			float removeHoverAlpha = GetHitAlpha(IslandHit.ShelfRemove, removeHovered, index);
			float removePressAmount = GetHitScale(IslandHit.ShelfRemove, IsPressedHit(IslandHit.ShelfRemove, pointer, removeHitBounds, index), index);
			canvas.Save();
			float removeScale = 1f - 0.12f * removePressAmount;
			canvas.Scale(removeScale, removeScale, removeBounds.MidX, removeBounds.MidY);
			_fillPaint.Color = Theme.Pill.WithAlpha((byte)(255f * opacity));
			canvas.DrawOval(SKRect.Inflate(removeBounds, 1.5f, 1.5f), _fillPaint);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)((51f + 45f * removeHoverAlpha) * opacity));
			canvas.DrawOval(removeBounds, _fillPaint);
			DrawCloseIcon(canvas, removeBounds.MidX, removeBounds.MidY, 2.5f, GetForegroundColor().WithAlpha((byte)(240f * MathF.Max(hoverAlpha, 0.5f) * opacity)));
			canvas.Restore();
			_shelfHitRegions.Add((IslandHit.ShelfRemove, removeHitBounds, index));
		}
	}

	private void DrawShelfSelectionBadge(SKCanvas canvas, SKPoint center, bool selected, float hover, float opacity)
	{
		_fillPaint.Color = Theme.Pill.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(center, 10f, _fillPaint);
		if (selected)
		{
			_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(center, 8.5f, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, center.X, center.Y, 11f, Theme.OnAccent.WithAlpha((byte)(255f * opacity)));
		}
		else
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 28f * hover) * opacity));
			canvas.DrawCircle(center, 8.5f, _fillPaint);
			_hairlineStrokePaint.StrokeWidth = 1.4f;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)((160f + 80f * hover) * opacity));
			canvas.DrawCircle(center, 7.8f, _hairlineStrokePaint);
		}
	}

	private static SKRect ToCanvasRect(ShelfRect rect)
	{
		return new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
	}

	private string EllipsizeFileName(string fileName, SKFont font, float maxWidth)
	{
		if (MeasureTextWidth(font, fileName) <= maxWidth)
		{
			return fileName;
		}
		string extension = Path.GetExtension(fileName);
		int length = extension.Length;
		if (length > 6 || length == 0)
		{
			return EllipsizeText(fileName, font, maxWidth);
		}
		return EllipsizeText(fileName.Substring(0, fileName.Length - length), font, maxWidth - MeasureTextWidth(font, extension)) + extension;
	}

	internal override void DisposeResources()
	{
		_shelfEmptyDashEffect?.Dispose();
		_shelfEmptyDashEffect = null;
		_shelfDropDashEffect?.Dispose();
		_shelfDropDashEffect = null;
		_imagePathPaint?.Dispose();
		_imagePathPaint = null;
		_shelfPreviewBuilder?.Dispose();
		_shelfPreviewBuilder = null;
		ClearShelfPreviewShaders();
	}
}
