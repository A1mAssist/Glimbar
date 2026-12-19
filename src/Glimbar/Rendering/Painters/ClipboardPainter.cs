using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class ClipboardPainter(IIslandPaintContext context, ScrollingPainter scrolling) : IslandPainterBase(context)
{
	internal readonly record struct ClipboardIndexKey(
		IReadOnlyList<ClipboardEntry> Entries, IReadOnlyList<Snippet> Snippets, ClipFilter Filter,
		int EntryCount, int SnippetCount)
	{
		internal bool Matches(in ClipboardIndexKey other) =>
			ReferenceEquals(Entries, other.Entries) && ReferenceEquals(Snippets, other.Snippets) &&
			Filter == other.Filter && EntryCount == other.EntryCount && SnippetCount == other.SnippetCount;
	}

	private readonly ScrollingPainter _scrolling = scrolling;
	private static readonly SKColor PinnedMint = new SKColor(99, 230, 190);
	private readonly List<int> _visibleClipboardIndices = new List<int>();
	private readonly HashSet<string> _snippetTexts = new HashSet<string>(StringComparer.Ordinal);
	private ClipboardIndexKey _visibleIndexKey;
	private bool _visibleIndexKeyValid;
	private readonly int[] _clipboardFilterCounts = new int[ClipboardCaptureFilter.All.Count];
	private readonly Dictionary<string, ShelfItem> _shelfItemCache = new Dictionary<string, ShelfItem>();
	private ClipFilter _lastClipboardFilter;
	private readonly ConditionalWeakTable<ClipboardEntry, ClipboardTextCache> _clipboardTextCaches = new ConditionalWeakTable<ClipboardEntry, ClipboardTextCache>();
	private readonly ConditionalWeakTable<Snippet, string> _snippetTextCaches = new ConditionalWeakTable<Snippet, string>();
	private ClipboardEntry[] _previousClipboardEntries = Array.Empty<ClipboardEntry>();
	private readonly Dictionary<(long Ticks, int Length), ClipboardContentMatch> _clipboardMatchCache = new Dictionary<(long, int), ClipboardContentMatch>();
	private float _clipboardScrollOffset = float.NaN;
	private SKPathEffect? _clipboardEmptyDashEffect;

	internal int ClipboardScrollUnitCount { get; private set; }
	internal int VisibleClipboardUnits { get; private set; } = 3;
	internal bool ClipboardList { get; set; }

	internal void DrawClipboardPanel(SKCanvas canvas, SKRect rect, float opacity, PanelContent content)
	{
		SKPoint? pointer = GetPanelPointer();
		SKRect body = new SKRect(rect.Left + 16f, rect.Top + 28f - 2f, rect.Right - 16f, rect.Bottom - 12f);
		IReadOnlyList<ClipboardEntry> entries = content.Clipboard;
		IReadOnlyList<Snippet> snippets = content.Snippets ?? Array.Empty<Snippet>();
		ClipFilter filter = content.ClipboardFilter;
		float toolbarY = body.Top + 11f;
		bool showClear = filter == ClipFilter.All && entries.Count > 0;
		float clearWidth = showClear ? MeasureTextWidth(_captionFont, GlimbarLocalization.Translate("Clear")) + 24f : 0f;
		float clearRight = body.Right - 28f;
		DrawClipboardFilterBar(canvas, body.Left, clearRight - clearWidth, toolbarY, entries, filter, opacity, pointer);
		if (showClear) DrawClipboardClearButton(canvas, clearRight, toolbarY, opacity, pointer);
		DrawClipboardLayoutToggle(canvas, body.Right, toolbarY, opacity, pointer);
		SKRect viewport = new SKRect(body.Left, body.Top + 22f + 8f, body.Right, body.Bottom);
		if (filter != _lastClipboardFilter)
		{
			_lastClipboardFilter = filter;
			_clipboardScrollOffset = float.NaN;
		}
		EnsureVisibleClipboardIndices(entries, snippets, filter);
		ClipboardScrollUnitCount = _visibleClipboardIndices.Count;
		if (_visibleClipboardIndices.Count == 0)
		{
			DrawClipboardEmptyState(canvas, viewport, filter, entries.Count == 0, opacity);
			return;
		}
		if (ClipboardList)
		{
			DrawCompactClipboardGrid(canvas, viewport, content, entries, snippets, filter, opacity, pointer);
			return;
		}
		const float cardStride = 122f;
		VisibleClipboardUnits = Math.Max(1, (int)((viewport.Width + 10f) / cardStride));
		float targetColumn = Math.Clamp(content.ClipboardScroll, 0f, Math.Max(0, _visibleClipboardIndices.Count - VisibleClipboardUnits));
		float scrollX = AnimateScrollOffset(ref _clipboardScrollOffset, targetColumn * cardStride);
		bool canScrollRight = (float)_visibleClipboardIndices.Count * cardStride - 10f - scrollX > viewport.Width + 1f;
		SKRect clipBounds = new SKRect(viewport.Left - 4f, viewport.Top - 6f, viewport.Right + 4f, viewport.Bottom + 2f);
		bool fadeEdges = scrollX > 1f || canScrollRight;
		canvas.Save();
		canvas.ClipRect(clipBounds);
		if (fadeEdges)
			canvas.SaveLayer(clipBounds, null);
		int firstCardHit = HitRegionCount;
		SKPoint? cardPointer = IsPointInRect(pointer, clipBounds) ? pointer : null;
		for (int column = 0; column < _visibleClipboardIndices.Count; column++)
		{
			float cardLeft = viewport.Left + (float)column * cardStride - scrollX;
			if (cardLeft > viewport.Right || cardLeft + 112f < viewport.Left)
			{
				continue;
			}
			SKRect cardBounds = SKRect.Create(cardLeft, viewport.Top, 112f, viewport.Height);
			int sourceIndex = _visibleClipboardIndices[column];
			if (filter == ClipFilter.Snippets)
			{
				DrawSnippetCard(canvas, cardBounds, snippets[sourceIndex], sourceIndex, opacity, cardPointer, snippets[sourceIndex].Text == content.ClipboardCopied);
				continue;
			}
			ClipboardEntry entry = entries[sourceIndex];
			DrawClipboardCard(canvas, cardBounds, entry, sourceIndex, opacity, cardPointer, content.ShelfThumbnail, entry.Text == content.ClipboardCurrent, entry.Text == content.ClipboardCopied, !entry.IsImage && !entry.IsFiles && _snippetTexts.Contains(entry.Text));
		}
		ClipHitRegions(firstCardHit, clipBounds);
		if (fadeEdges)
		{
			_scrolling.ApplyHorizontalEdgeFade(canvas, clipBounds, scrollX > 1f, canScrollRight);
			canvas.Restore();
		}
		canvas.Restore();
		_scrolling.DrawStripNavigation(canvas, viewport, scrollX > 1f, canScrollRight, opacity, pointer);
	}

	private void EnsureVisibleClipboardIndices(IReadOnlyList<ClipboardEntry> entries, IReadOnlyList<Snippet> snippets, ClipFilter filter)
	{
		ClipboardIndexKey key = new(entries, snippets, filter, entries.Count, snippets.Count);
		if (_visibleIndexKeyValid && _visibleIndexKey.Matches(in key))
			return;
		_visibleIndexKey = key;
		_visibleIndexKeyValid = true;
		_snippetTexts.Clear();
		for (int snippetIndex = 0; snippetIndex < snippets.Count; snippetIndex++)
		{
			if (snippets[snippetIndex].Text is { } text)
			{
				_snippetTexts.Add(text);
			}
		}
		_visibleClipboardIndices.Clear();
		if (filter == ClipFilter.Snippets)
		{
			for (int snippetIndex = 0; snippetIndex < snippets.Count; snippetIndex++)
			{
				if (!string.IsNullOrWhiteSpace(snippets[snippetIndex].Text))
				{
					_visibleClipboardIndices.Add(snippetIndex);
				}
			}
		}
		else
		{
			for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
			{
				if (MatchesClipFilter(filter, entries[entryIndex]))
				{
					_visibleClipboardIndices.Add(entryIndex);
				}
			}
		}
	}

	private void DrawClipboardFilterBar(SKCanvas canvas, float left, float right, float centerY, IReadOnlyList<ClipboardEntry> entries, ClipFilter filter, float opacity, SKPoint? pointer)
	{
		UpdateClipboardFilterCounts(entries);
		float totalTabWidth = 0f;
		int visibleTabCount = 0;
		for (int filterIndex = 0; filterIndex < _clipboardFilterCounts.Length; filterIndex++)
		{
			if (ShouldShowClipboardFilter(ClipboardCaptureFilter.All[filterIndex], filterIndex, filter))
			{
				totalTabWidth += MeasureTextWidth(_captionFont, GetClipFilterLabel(ClipboardCaptureFilter.All[filterIndex])) + 18f;
				visibleTabCount++;
			}
		}
		bool compact = totalTabWidth + (float)(visibleTabCount - 1) * 4f > right - left;
		float tabLeft = left;
		for (int index = 0; index < _clipboardFilterCounts.Length; index++)
		{
			ClipFilter tabFilter = ClipboardCaptureFilter.All[index];
			if (ShouldShowClipboardFilter(tabFilter, index, filter))
			{
				bool selected = tabFilter == filter;
				float labelWidth = MeasureTextWidth(_captionFont, GetClipFilterLabel(tabFilter));
				float tabWidth = compact ? (selected ? labelWidth + 18f + 13f : 26f) : labelWidth + 18f;
				DrawClipboardFilterTab(canvas, SKRect.Create(tabLeft, centerY - 11f, tabWidth, 22f), tabFilter, !compact | selected, compact & selected, selected, opacity, pointer);
				tabLeft += tabWidth + 4f;
			}
		}
	}

	private void UpdateClipboardFilterCounts(IReadOnlyList<ClipboardEntry> entries)
	{
		bool unchanged = entries.Count == _previousClipboardEntries.Length;
		int entryIndex = 0;
		while (unchanged && entryIndex < entries.Count)
		{
			unchanged = ReferenceEquals(entries[entryIndex], _previousClipboardEntries[entryIndex]);
			entryIndex++;
		}
		if (unchanged)
		{
			return;
		}
		Array.Clear(_clipboardFilterCounts);
		foreach (ClipboardEntry entry in entries)
		{
			for (int filterIndex = 0; filterIndex < _clipboardFilterCounts.Length; filterIndex++)
			{
				ClipFilter filter = ClipboardCaptureFilter.All[filterIndex];
				bool alwaysVisible = filter is ClipFilter.All or ClipFilter.Snippets;
				if (!alwaysVisible && MatchesClipFilter(filter, entry))
				{
					_clipboardFilterCounts[filterIndex]++;
				}
			}
		}
		_previousClipboardEntries = entries.ToArray();
	}

	private bool ShouldShowClipboardFilter(ClipFilter filter, int index, ClipFilter selectedFilter)
	{
		bool alwaysVisible = filter is ClipFilter.All or ClipFilter.Snippets;
		return alwaysVisible || filter == selectedFilter || _clipboardFilterCounts[index] > 0;
	}

	private static string GetClipFilterLabel(ClipFilter filter)
	{
		return filter switch
		{
			ClipFilter.All => GlimbarLocalization.Translate("All"),
			ClipFilter.Text => GlimbarLocalization.Translate("Text"),
			ClipFilter.Links => GlimbarLocalization.Translate("Links"),
			ClipFilter.Images => GlimbarLocalization.Translate("Images"),
			ClipFilter.Files => GlimbarLocalization.Translate("Files"),
			ClipFilter.Pinned => GlimbarLocalization.Translate("Pinned"),
			_ => GlimbarLocalization.Translate("Snippets"),
		};
	}

	private static GlimbarIcon GetClipFilterIcon(ClipFilter filter)
	{
		return filter switch
		{
			ClipFilter.All => GlimbarIcon.Clipboard,
			ClipFilter.Text => GlimbarIcon.Type,
			ClipFilter.Links => GlimbarIcon.Globe,
			ClipFilter.Images => GlimbarIcon.Image,
			ClipFilter.Files => GlimbarIcon.Folder,
			ClipFilter.Pinned => GlimbarIcon.Pin,
			_ => GlimbarIcon.Bookmark,
		};
	}

	private void DrawClipboardFilterTab(SKCanvas canvas, SKRect bounds, ClipFilter filter, bool showLabel, bool showIcon, bool selected, float opacity, SKPoint? pointer)
	{
		float hover = GetHitAlpha(IslandHit.ClipboardFilter, IsPointInRect(pointer, bounds), (int)filter);
		float radius = ScaleByPanelFactor(bounds.Height / 2f);
		_fillPaint.Color = (selected ? GetForegroundColor().WithAlpha((byte)(238f * opacity)) : GetContrastColor().WithAlpha((byte)((14f + 20f * hover) * opacity)));
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		SKColor ink = (selected ? GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity)) : GetForegroundColor().WithAlpha((byte)((168f + 80f * hover) * opacity)));
		if (!showLabel)
		{
			IconPainter.DrawCenteredIcon(canvas, GetClipFilterIcon(filter), bounds.MidX, bounds.MidY, 12f, ink);
		}
		else
		{
			if (showIcon)
			{
				IconPainter.DrawCenteredIcon(canvas, GetClipFilterIcon(filter), bounds.Left + 14f, bounds.MidY, 11f, ink);
			}
			_textPaint.Color = ink;
			DrawText(canvas, GetClipFilterLabel(filter), showIcon ? (bounds.Left + 22f) : (bounds.Left + 9f), bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		RegisterHit(IslandHit.ClipboardFilter, bounds, (int)filter);
	}

	private void DrawClipboardClearButton(SKCanvas canvas, float right, float centerY, float opacity, SKPoint? pointer)
	{
		string label = GlimbarLocalization.Translate("Clear");
		float buttonWidth = MeasureTextWidth(_captionFont, label) + 16f;
		SKRect button = SKRect.Create(right - buttonWidth, centerY - 11f, buttonWidth, 22f);
		float hover = GetHitAlpha(IslandHit.ClipboardClear, IsPointInRect(pointer, button));
		DrawHoverHighlight(canvas, button, 8f, hover * 0.6f, opacity);
		_textPaint.Color = IslandPaintColors.Blend(GetForegroundColor().WithAlpha(160), _removeRed, hover).WithAlpha((byte)((160f + 95f * hover) * opacity));
		DrawText(canvas, label, button.MidX, centerY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(IslandHit.ClipboardClear, button);
	}

	private void DrawClipboardEmptyState(SKCanvas canvas, SKRect bounds, ClipFilter filter, bool historyEmpty, float opacity)
	{
		GlimbarIcon icon;
		string title;
		string hint;
		if (!historyEmpty || filter != ClipFilter.All)
		{
			(icon, title, hint) = filter switch
			{
				ClipFilter.Text => (GlimbarIcon.Type, GlimbarLocalization.Translate("No text yet"), GlimbarLocalization.Translate("Copied words land here.")),
				ClipFilter.Links => (GlimbarIcon.Globe, GlimbarLocalization.Translate("No links yet"), GlimbarLocalization.Translate("Copy a web address and it shows here.")),
				ClipFilter.Images => (GlimbarIcon.Image, GlimbarLocalization.Translate("No images yet"), GlimbarLocalization.Translate("Copy a picture, or a photo in File Explorer.")),
				ClipFilter.Files => (GlimbarIcon.Folder, GlimbarLocalization.Translate("No files yet"), GlimbarLocalization.Translate("Copy files in File Explorer to paste them again from here.")),
				ClipFilter.Pinned => (GlimbarIcon.Pin, GlimbarLocalization.Translate("Nothing pinned"), GlimbarLocalization.Translate("Pin a card to keep it for good.")),
				ClipFilter.Snippets => (GlimbarIcon.Bookmark, GlimbarLocalization.Translate("No snippets yet"), GlimbarLocalization.Translate("Bookmark a text card, or add snippets in Settings.")),
				_ => (GlimbarIcon.Copy, GlimbarLocalization.Translate("Copy anything"), GlimbarLocalization.Translate("Ctrl+C, and it lands here. Pin the ones you keep.")),
			};
		}
		else
		{
			title = GlimbarLocalization.Translate("Copy anything");
			hint = GlimbarLocalization.Translate("Ctrl+C, and it lands here. Pin the ones you keep.");
			icon = GlimbarIcon.Copy;
		}
		float stackX = bounds.Left + 64f;
		float midY = bounds.MidY;
		_clipboardEmptyDashEffect ??= SKPathEffect.CreateDash(new float[2] { 5f, 4f }, 0f);
		_hairlineStrokePaint.StrokeWidth = 1.2f;
		_hairlineStrokePaint.PathEffect = _clipboardEmptyDashEffect;
		(float, float, int)[] cardLayers = new (float, float, int)[3]
		{
			(-9f, -18f, 38),
			(9f, 18f, 38),
			(0f, 0f, 72)
		};
		foreach (var (degrees, offsetX, alpha) in cardLayers)
		{
			canvas.Save();
			canvas.RotateDegrees(degrees, stackX + offsetX, midY + 30f);
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)((float)alpha * opacity));
			DrawRoundRect(canvas, SKRect.Create(stackX + offsetX - 26f, midY - 34f, 52f, 64f), 9f, _hairlineStrokePaint);
			canvas.Restore();
		}
		_hairlineStrokePaint.PathEffect = null;
		IconPainter.DrawCenteredIcon(canvas, icon, stackX, midY - 2f, 18f, GetForegroundColor().WithAlpha((byte)(160f * opacity)));
		float textLeft = bounds.Left + 128f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, title, textLeft, midY - 2f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(128, opacity);
		string[] hintLines = WrapPreviewText(hint, _captionFont, bounds.Right - 4f - textLeft, 2);
		for (int line = 0; line < hintLines.Length; line++)
		{
			DrawText(canvas, hintLines[line], textLeft, midY + 14f + (float)line * 13f, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private ClipboardContentMatch GetClipboardContentMatch(ClipboardEntry entry)
	{
		(long, int) key = (entry.At.UtcTicks, entry.Text.Length);
		if (_clipboardMatchCache.TryGetValue(key, out var match))
		{
			return match;
		}
		match = ClipboardContentMatch.ClassifyText((entry.Text.Length > 4000) ? entry.Text.Substring(0, 4000) : entry.Text);
		if (_clipboardMatchCache.Count > 256)
		{
			_clipboardMatchCache.Clear();
		}
		_clipboardMatchCache[key] = match;
		return match;
	}

	private static (SKColor Tint, GlimbarIcon Icon, string Word) GetClipboardTextBadge(ClipboardContentMatch match)
	{
		return match.Type switch
		{
			ClipType.Link => (Tint: new SKColor(90, 200, 250), Icon: GlimbarIcon.Globe, Word: GlimbarLocalization.Translate("Link")),
			ClipType.Colour => (Tint: new SKColor(byte.MaxValue, 55, 95), Icon: GlimbarIcon.Palette, Word: GlimbarLocalization.Translate("Colour")),
			ClipType.Path => (Tint: new SKColor(byte.MaxValue, 196, 61), Icon: GlimbarIcon.Folder, Word: GlimbarLocalization.Translate("Path")),
			ClipType.Code => (Tint: new SKColor(218, 143, byte.MaxValue), Icon: GlimbarIcon.Terminal, Word: (match.Detail == "command") ? GlimbarLocalization.Translate("Command") : GlimbarLocalization.Translate("Code")),
			_ => (Tint: new SKColor(201, 198, 190), Icon: GlimbarIcon.Type, Word: GlimbarLocalization.Translate("Text")),
		};
	}

	private ClipboardTextCache GetClipboardTextCache(ClipboardEntry entry)
	{
		return _clipboardTextCaches.GetValue(entry, source => new ClipboardTextCache(source.Text.Trim()));
	}

	private string GetSnippetText(Snippet source)
	{
		return _snippetTextCaches.GetValue(source, (Snippet snippet) => snippet.Text.Trim());
	}

	private bool MatchesClipFilter(ClipFilter filter, ClipboardEntry entry)
	{
		return ClipboardCaptureFilter.MatchesEntry(filter, (!entry.IsImage && !entry.IsFiles) ? GetClipboardContentMatch(entry).Type : ClipType.Text, entry.IsImage, entry.Files, entry.Pinned);
	}

	private void DrawClipboardLayoutToggle(SKCanvas canvas, float right, float centerY, float opacity, SKPoint? pointer)
	{
		SKRect button = SKRect.Create(right - 24f, centerY - 11f, 24f, 22f);
		float hover = GetHitAlpha(IslandHit.ClipboardLayout, IsPointInRect(pointer, button));
		DrawHoverHighlight(canvas, button, 8f, hover, opacity);
		IconPainter.DrawCenteredIcon(canvas, ClipboardList ? GlimbarIcon.GalleryHorizontal : GlimbarIcon.LayoutGrid, button.MidX, button.MidY, 14f, GetForegroundColor().WithAlpha((byte)((168f + 80f * hover) * opacity)));
		RegisterHit(IslandHit.ClipboardLayout, button);
	}

	internal sealed class ClipboardTextCache(string text)
	{
		public string TrimmedText { get; } = text;
		public string? PathAndQuery { get; set; }
	}

	internal override void DisposeResources()
	{
		_clipboardEmptyDashEffect?.Dispose();
		_clipboardEmptyDashEffect = null;
		ClearClipboardFileGradientShaders();
	}
}
