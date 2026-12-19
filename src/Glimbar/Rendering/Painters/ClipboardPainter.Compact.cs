using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class ClipboardPainter
{
	private void DrawCompactClipboardGrid(SKCanvas canvas, SKRect rect, PanelContent content, IReadOnlyList<ClipboardEntry> entries, IReadOnlyList<Snippet> snippets, ClipFilter filter, float opacity, SKPoint? pointer)
	{
		int rowCount = (_visibleClipboardIndices.Count + 1) / 2;
		const float rowStride = 42f;
		ClipboardScrollUnitCount = rowCount;
		VisibleClipboardUnits = Math.Max(1, (int)((rect.Height + 6f) / rowStride));
		float targetRow = Math.Clamp(content.ClipboardScroll, 0f, Math.Max(0, rowCount - VisibleClipboardUnits));
		float scrollY = AnimateScrollOffset(ref _clipboardScrollOffset, targetRow * rowStride);
		bool canScrollDown = (float)rowCount * rowStride - 6f - scrollY > rect.Height + 1f;
		float columnWidth = (rect.Width - 8f) / 2f;
		SKRect clipBounds = new SKRect(rect.Left - 4f, rect.Top - 4f, rect.Right + 4f, rect.Bottom + 2f);
		bool fadeEdges = scrollY > 1f || canScrollDown;
		canvas.Save();
		canvas.ClipRect(clipBounds);
		if (fadeEdges)
			canvas.SaveLayer(clipBounds, null);
		int firstCardHit = HitRegionCount;
		if (!IsPointInRect(pointer, clipBounds)) pointer = null;
		for (int slot = 0; slot < _visibleClipboardIndices.Count; slot++)
		{
			float cardTop = rect.Top + (float)(slot / 2) * rowStride - scrollY;
			if (cardTop > rect.Bottom || cardTop + 36f < rect.Top)
			{
				continue;
			}
			SKRect cardBounds = SKRect.Create(rect.Left + (float)(slot % 2) * (columnWidth + 8f), cardTop, columnWidth, 36f);
			int sourceIndex = _visibleClipboardIndices[slot];
			if (filter == ClipFilter.Snippets)
			{
				DrawSnippetCardCompact(canvas, cardBounds, snippets[sourceIndex], sourceIndex, opacity, pointer, snippets[sourceIndex].Text == content.ClipboardCopied);
				continue;
			}
			ClipboardEntry entry = entries[sourceIndex];
			DrawClipboardCardCompact(canvas, cardBounds, entry, sourceIndex, opacity, pointer, content.ShelfThumbnail, entry.Text == content.ClipboardCurrent, entry.Text == content.ClipboardCopied, !entry.IsImage && !entry.IsFiles && _snippetTexts.Contains(entry.Text));
		}
		ClipHitRegions(firstCardHit, clipBounds);
		if (fadeEdges)
		{
			_scrolling.DrawVerticalEdgeFade(canvas, clipBounds, scrollY > 1f, canScrollDown);
			canvas.Restore();
		}
		canvas.Restore();
	}

	private void DrawClipboardRoundedBackground(SKCanvas canvas, SKRect bounds, float hover, float press, float opacity)
	{
		canvas.Save();
		float scale = 1f - 0.03f * press;
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.07f + 0.04f * hover).WithAlpha((byte)(255f * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(10f), _fillPaint);
	}

	private void DrawCompactClipboardIcon(SKCanvas canvas, SKRect bounds, SKColor tint, GlimbarIcon icon, SKImage? picture, SKColor? background, float opacity)
	{
		float radius = ScaleByPanelFactor(7f);
		if (picture != null)
		{
			canvas.Save();
			ClipRoundRect(canvas, bounds, radius);
			canvas.DrawImage(picture, GetAspectFillRect(picture, bounds), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			canvas.Restore();
			return;
		}
		_fillPaint.Color = (background ?? tint.WithAlpha(46)).WithAlpha((byte)((float)((!background.HasValue) ? 46 : 255) * opacity));
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		if (!background.HasValue)
		{
			IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, 13f, tint.WithAlpha((byte)(255f * opacity)));
		}
	}

	private void DrawClipboardCardCompact(SKCanvas canvas, SKRect bounds, ClipboardEntry entry, int index, float opacity, SKPoint? pointer, Func<string, SKImage?>? thumbnail, bool isCurrent, bool justCopied, bool isSnippet)
	{
		bool hovered = IsPointInRect(pointer, bounds);
		float hover = GetHitAlpha(IslandHit.ClipboardItem, hovered, index);
		float press = GetHitScale(IslandHit.ClipboardItem, IsPressedHit(IslandHit.ClipboardItem, pointer, bounds, index), index);
		RegisterHit(IslandHit.ClipboardItem, bounds, index);
		ClipboardContentMatch match = ((entry.IsImage || entry.IsFiles) ? default(ClipboardContentMatch) : GetClipboardContentMatch(entry));
		(SKColor tint, GlimbarIcon icon, string badge) = entry.IsImage
			? (_liveGreen, GlimbarIcon.Image, GlimbarLocalization.Translate("Image"))
			: entry.Files is { Count: > 0 } files ? GetClipboardFileBadge(files, entry.Folders) : GetClipboardTextBadge(match);
		DrawClipboardRoundedBackground(canvas, bounds, hover, press, opacity);
		SKRect iconBounds = SKRect.Create(bounds.Left + 6f, bounds.MidY - 12f, 24f, 24f);
		string? imagePath = entry.ImagePath;
		if (imagePath is null && entry.Files is [var file] && ClipboardCaptureFilter.IsImageFile(file))
		{
			imagePath = file;
		}
		SKColor? swatch = !entry.IsImage && !entry.IsFiles && match.Type == ClipType.Colour
			? new SKColor((byte)(match.Rgb >> 16), (byte)(match.Rgb >> 8), (byte)match.Rgb)
			: null;
		DrawCompactClipboardIcon(canvas, iconBounds, tint, icon, (imagePath == null) ? null : thumbnail?.Invoke(imagePath), swatch, opacity);
		bool showActions = hovered || hover > 0.02f;
		bool canSaveSnippet = !entry.IsImage && !entry.IsFiles;
		float actionsWidth = (canSaveSnippet ? 66f : 44f) + 4f;
		string timeText = (isCurrent ? GlimbarLocalization.Translate("Now") : FormatRelativeTime(entry.At));
		float textLeft = iconBounds.Right + 8f;
		float textRight = bounds.Right - 8f - (showActions ? actionsWidth : (entry.Pinned ? 16f : 0f));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(GetClipboardSubtitle(entry, match), _captionFont, Math.Max(10f, textRight - textLeft)), textLeft, bounds.Top + 15f, SKTextAlign.Left, _captionFont, _textPaint);
		if (justCopied)
		{
			_textPaint.Color = _liveGreen.WithAlpha((byte)(255f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Copied"), textLeft, bounds.Top + 29f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		else
		{
			_textPaint.Color = (isCurrent ? GetAccentColor().WithAlpha((byte)(255f * opacity)) : GetMutedTextColor(128, opacity));
			DrawText(canvas, EllipsizeText(badge + " · " + timeText, _captionFont, Math.Max(10f, textRight - textLeft)), textLeft, bounds.Top + 29f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		if (entry.Pinned && !showActions)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pin, bounds.Right - 13f, bounds.MidY, 10f, _pinOrange.WithAlpha((byte)(255f * opacity)), true);
		}
		canvas.Restore();
		if (isCurrent)
		{
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetAccentColor().WithAlpha((byte)(230f * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(bounds, -0.75f, -0.75f), ScaleByPanelFactor(9.25f), _hairlineStrokePaint);
		}
		if (showActions)
		{
			DrawCompactClipboardActions(canvas, bounds, entry, index, opacity, pointer, hovered, hover, isSnippet, canSaveSnippet);
		}
	}

	private string GetClipboardSubtitle(ClipboardEntry entry, ClipboardContentMatch match)
	{
		if (entry.ImagePath != null)
		{
			return $"{entry.Width} × {entry.Height}";
		}
		IReadOnlyList<string>? files = entry.Files;
		if (files != null && files.Count > 0)
		{
			if (files.Count != 1)
			{
				return GlimbarLocalization.TranslateFormat("{0} files", files.Count);
			}
			return GetClipboardFileInfo(files[0], entry.Folders).Name;
		}
		string trimmedText = GetClipboardTextCache(entry).TrimmedText;
		switch (match.Type)
		{
			case ClipType.Link:
			case ClipType.Colour:
				return match.Detail;
			case ClipType.Path:
				{
					string fileName = Path.GetFileName(trimmedText.TrimEnd(new char[2] { '\\', '/' }));
					if (fileName != null && fileName.Length > 0)
					{
						return fileName;
					}
					break;
				}
		}
		return NormalizeClipboardPreview(trimmedText);
	}

	private static string NormalizeClipboardPreview(string text)
	{
		int lineBreak = text.IndexOfAny(new char[2] { '\r', '\n' });
		return ((lineBreak < 0) ? text : text.Substring(0, lineBreak)).Trim();
	}

	private void DrawCompactClipboardActions(SKCanvas canvas, SKRect bounds, ClipboardEntry entry, int index, float opacity, SKPoint? pointer, bool hovered, float hover, bool isSnippet, bool canSaveSnippet)
	{
		float visibility = MathF.Max(hover, 0.4f);
		SKRect removeBounds = SKRect.Create(bounds.Right - 26f, bounds.MidY - 10f, 20f, 20f);
		SKRect pinBounds = SKRect.Create(removeBounds.Left - 22f, removeBounds.Top, 20f, 20f);
		SKRect snippetBounds = SKRect.Create(pinBounds.Left - 22f, removeBounds.Top, 20f, 20f);
		DrawHoverHighlight(canvas, pinBounds, 7f, GetHitAlpha(IslandHit.ClipboardPin, IsPointInRect(pointer, pinBounds), index), opacity);
		DrawHoverHighlight(canvas, removeBounds, 7f, GetHitAlpha(IslandHit.ClipboardRemove, IsPointInRect(pointer, removeBounds), index), opacity);
		DrawCloseIcon(canvas, removeBounds.MidX, removeBounds.MidY, 2.5f, GetForegroundColor().WithAlpha((byte)(192f * visibility * opacity)));
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pin, pinBounds.MidX, pinBounds.MidY, 12f, (entry.Pinned ? _pinOrange : GetForegroundColor()).WithAlpha((byte)((entry.Pinned ? 255f : (192f * visibility)) * opacity)), entry.Pinned);
		if (canSaveSnippet)
		{
			DrawHoverHighlight(canvas, snippetBounds, 7f, GetHitAlpha(IslandHit.ClipboardSnippet, IsPointInRect(pointer, snippetBounds), index), opacity);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bookmark, snippetBounds.MidX, snippetBounds.MidY, 12f, (isSnippet ? PinnedMint : GetForegroundColor()).WithAlpha((byte)((isSnippet ? 255f : (192f * visibility)) * opacity)), isSnippet);
		}
		if (hovered)
		{
			RegisterHit(IslandHit.ClipboardPin, SKRect.Inflate(pinBounds, 1f, 1f), index);
			RegisterHit(IslandHit.ClipboardRemove, SKRect.Inflate(removeBounds, 1f, 1f), index);
			if (canSaveSnippet)
			{
				RegisterHit(IslandHit.ClipboardSnippet, SKRect.Inflate(snippetBounds, 1f, 1f), index);
			}
		}
	}

	private void DrawSnippetCardCompact(SKCanvas canvas, SKRect bounds, Snippet snippet, int index, float opacity, SKPoint? pointer, bool justCopied)
	{
		bool hovered = IsPointInRect(pointer, bounds);
		float hover = GetHitAlpha(IslandHit.SnippetItem, hovered, index);
		float press = GetHitScale(IslandHit.SnippetItem, IsPressedHit(IslandHit.SnippetItem, pointer, bounds, index), index);
		RegisterHit(IslandHit.SnippetItem, bounds, index);
		DrawClipboardRoundedBackground(canvas, bounds, hover, press, opacity);
		SKRect iconBounds = SKRect.Create(bounds.Left + 6f, bounds.MidY - 12f, 24f, 24f);
		DrawCompactClipboardIcon(canvas, iconBounds, PinnedMint, GlimbarIcon.Bookmark, null, null, opacity);
		bool showRemove = hovered || hover > 0.02f;
		float textLeft = iconBounds.Right + 8f;
		float textWidth = Math.Max(10f, bounds.Right - 8f - (showRemove ? 28f : 0f) - textLeft);
		string title = snippet.Name.Trim();
		if (title.Length == 0) title = ClipboardCaptureFilter.BuildSnippetLabel(snippet.Text);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(title, _captionFont, textWidth), textLeft, bounds.Top + 15f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = (justCopied ? _liveGreen.WithAlpha((byte)(255f * opacity)) : GetMutedTextColor(128, opacity));
		DrawText(canvas, justCopied ? GlimbarLocalization.Translate("Copied") : EllipsizeText(NormalizeClipboardPreview(GetSnippetText(snippet)), _captionFont, textWidth), textLeft, bounds.Top + 29f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Restore();
		if (showRemove)
		{
			SKRect removeBounds = SKRect.Create(bounds.Right - 26f, bounds.MidY - 10f, 20f, 20f);
			DrawHoverHighlight(canvas, removeBounds, 7f, GetHitAlpha(IslandHit.SnippetRemove, IsPointInRect(pointer, removeBounds), index), opacity);
			DrawCloseIcon(canvas, removeBounds.MidX, removeBounds.MidY, 2.5f, GetForegroundColor().WithAlpha((byte)(192f * MathF.Max(hover, 0.4f) * opacity)));
			if (hovered)
			{
				RegisterHit(IslandHit.SnippetRemove, SKRect.Inflate(removeBounds, 1f, 1f), index);
			}
		}
	}
}
