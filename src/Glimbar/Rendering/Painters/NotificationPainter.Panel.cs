using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class NotificationPainter
{
	private const float NoticeGap = 7f;
	private const float NoticeHeaderHeight = 22f;
	private const float NoticeCardHeight = 44f;
	private readonly record struct NoticeLayout(NoticeRow Row, NoticeEntry Entry, float Top, float Height,
		float StackDepth, OpenNotice? Details, int Number);
	private readonly record struct OpenNotice(IReadOnlyList<string> Title, IReadOnlyList<string> Body, float Height);
	private readonly List<NoticeLayout> _noticeLayout = [];
	private readonly HashSet<NoticeEntry> _collapsedNoticeStacks = new HashSet<NoticeEntry>(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<string, (NoticeEntry Shown, int Position, double Since, int Direction)> _noticeStackTransitions = new Dictionary<string, (NoticeEntry, int, double, int)>(StringComparer.Ordinal);
	private double _lastNoticeFrameTime = double.NegativeInfinity;
	private DateTimeOffset _lastNoticeViewTime = DateTimeOffset.MinValue;
	private DateTimeOffset _noticesSeenThrough = DateTimeOffset.MinValue;
	private float _animatedNoticeScroll = float.NaN;
	private readonly Dictionary<NoticeEntry, float> _noticeHeights = new Dictionary<NoticeEntry, float>(ReferenceEqualityComparer.Instance);
	private readonly HashSet<NoticeEntry> _truncatedNotices = new HashSet<NoticeEntry>(ReferenceEqualityComparer.Instance);
	private float _noticeViewportWidth;
	private SKRect _noticeScrollTrack;

	internal void DrawNoticePanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		var inset = new SKRect(bounds.Left + 16, bounds.Top + 28, bounds.Right - 16, bounds.Bottom - 12);
		if (_animationClock - _lastNoticeFrameTime > 0.5)
		{
			_noticesSeenThrough = _lastNoticeViewTime;
			_animatedNoticeScroll = float.NaN;
			_noticeHeights.Clear();
		}
		_lastNoticeFrameTime = _animationClock;
		_lastNoticeViewTime = DateTimeOffset.Now;
		_noticeLayout.Clear();
		_truncatedNotices.Clear();
		_collapsedNoticeStacks.Clear();
		_noticeScrollTrack = SKRect.Empty;
		if (content.Notices.Count == 0)
		{
			NoticeScrollMetrics = default;
			_noticeHeights.Clear();
			_noticeStackTransitions.Clear();
			DrawEmptyNoticePanel(canvas, inset, opacity);
			return;
		}

		var viewport = new SKRect(inset.Left, inset.Top, inset.Right, inset.Bottom - 22);
		float height = MeasureNoticeLayout(content, viewport);
		bool dragging = PressedHit.Kind == IslandHit.NoticeScrollbar;
		float target = ScrollGeometry.ClampOffset(content.NoticesScroll, height, viewport.Height);
		float offset = dragging ? _animatedNoticeScroll = target : AnimateScrollOffset(ref _animatedNoticeScroll, target);
		bool scrollable = ScrollGeometry.CanScroll(height, viewport.Height);
		var pointer = GetPanelPointer();
		var clip = new SKRect(viewport.Left - 4, viewport.Top - 2, viewport.Right + 4, viewport.Bottom + 3);
		int saved = canvas.Save();
		try
		{
			canvas.ClipRect(clip);
			if (scrollable) canvas.SaveLayer(clip, null);
			foreach (var layout in _noticeLayout)
			{
				float y = viewport.Top + layout.Top - offset;
				if (y > clip.Bottom || y + layout.Height + 8 < clip.Top) continue;
				var rect = SKRect.Create(viewport.Left, y, viewport.Width, layout.Height);
				DrawNoticeRow(canvas, rect, viewport, layout, opacity, pointer);
			}
			if (scrollable)
				_scrolling.DrawVerticalEdgeFade(canvas, clip, offset > 1, offset < ScrollGeometry.GetScrollRange(height, viewport.Height) - 1);
		}
		finally
		{
			canvas.RestoreToCount(saved);
		}
		if (scrollable) DrawNoticeScrollbar(canvas, viewport, offset, height, opacity, pointer, dragging);
		string summary = scrollable ? FormatNoticeRange(offset, viewport.Height) : FormatNoticeCount(content.Notices);
		DrawPanelFooter(canvas, bounds, inset, opacity, summary, GlimbarLocalization.Translate("Clear all"), IslandHit.NoticeClear);
	}

	private void DrawEmptyNoticePanel(SKCanvas canvas, SKRect inset, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bell, inset.MidX, inset.MidY - 26, 22, GetForegroundColor().WithAlpha((byte)(128 * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(216 * opacity));
		DrawText(canvas, GlimbarLocalization.Translate("Nothing yet"), inset.MidX, inset.MidY + 4, SKTextAlign.Center, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, GlimbarLocalization.Translate("What the island says lands here. Click one to open it."),
			inset.MidX, inset.MidY + 20, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private float MeasureNoticeLayout(PanelContent content, SKRect viewport)
	{
		_noticeViewportWidth = viewport.Width;
		var rows = BuildNoticeRows(content);
		float top = 0, targetHeight = 0;
		int number = 0;
		foreach (var row in rows)
		{
			var entry = content.Notices[row.Index];
			OpenNotice? details = !row.Header && ReferenceEquals(entry, content.NoticeOpen)
				? MeasureOpenNotice(entry, viewport.Width, viewport.Height) : null;
			float target = row.Header ? NoticeHeaderHeight : details?.Height ?? NoticeCardHeight;
			float height = row.Header ? target : AnimateNoticeHeight(entry, target);
			float depth = row.Header ? 0 : row.More switch { 0 => 0, 1 => 4, _ => 7 };
			if (!row.Header) number++;
			_noticeLayout.Add(new(row, entry, top, height, depth, details, number));
			top += height + depth + NoticeGap;
			targetHeight += target + depth + NoticeGap;
		}
		// Drag geometry uses final heights so the thumb stays under the pointer during expansion.
		NoticeScrollMetrics = (targetHeight - NoticeGap, viewport.Height);
		if (_noticeHeights.Count > rows.Count * 2)
		{
			var active = new HashSet<NoticeEntry>(_noticeLayout.Select(item => item.Entry), ReferenceEqualityComparer.Instance);
			foreach (var entry in _noticeHeights.Keys.Where(entry => !active.Contains(entry)).ToArray())
				_noticeHeights.Remove(entry);
		}
		if (_noticeStackTransitions.Count > rows.Count)
		{
			var keys = rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
			foreach (var key in _noticeStackTransitions.Keys.Where(key => !keys.Contains(key)).ToArray())
				_noticeStackTransitions.Remove(key);
		}
		return top - NoticeGap;
	}

	private void DrawNoticeRow(SKCanvas canvas, SKRect rect, SKRect viewport, NoticeLayout layout, float opacity, SKPoint? pointer)
	{
		var row = layout.Row;
		if (row.Header)
		{
			DrawNoticeHeader(canvas, rect, viewport, layout.Entry, row.Index, row.More, opacity, pointer);
			return;
		}
		var (slide, fade) = row.More > 0 ? GetStackTransition(row, layout.Entry) : (0f, 1f);
		if (slide != 0)
		{
			canvas.Save();
			canvas.Translate(slide, 0);
		}
		DrawNoticeCard(canvas, rect, viewport, layout, opacity * fade, pointer);
		if (slide != 0) canvas.Restore();
	}

	private (float Slide, float Fade) GetStackTransition(NoticeRow row, NoticeEntry entry)
	{
		if (!_noticeStackTransitions.TryGetValue(row.Key, out var previous))
		{
			_noticeStackTransitions[row.Key] = (entry, row.Position, double.NegativeInfinity, 0);
			return (0, 1);
		}
		if (!ReferenceEquals(previous.Shown, entry))
		{
			int count = row.More + 1;
			bool forward = row.Position == (previous.Position + 1) % count;
			bool backward = row.Position == (previous.Position + count - 1) % count;
			previous = (entry, row.Position, _animationClock, backward && !forward ? -1 : 1);
			_noticeStackTransitions[row.Key] = previous;
		}
		if (ReduceMotion || previous.Direction == 0) return (0, 1);
		float progress = Math.Clamp((float)((_animationClock - previous.Since) / 0.22f), 0, 1);
		if (progress >= 1) return (0, 1);
		RequestRedraw();
		float remaining = (1 - progress) * (1 - progress) * (1 - progress);
		return (previous.Direction * 18 * remaining, 1 - 0.65f * remaining);
	}

	private string FormatNoticeRange(float offset, float viewportHeight)
	{
		int first = -1, last = -1, fallback = _noticeLayout.Count - 1;
		for (int index = 0; index < _noticeLayout.Count; index++)
		{
			var layout = _noticeLayout[index];
			float bottom = layout.Top + layout.Height;
			if (bottom > offset) fallback = Math.Min(fallback, index);
			float visible = Math.Min(bottom, offset + viewportHeight) - Math.Max(layout.Top, offset);
			if (visible < layout.Height / 2) continue;
			if (first < 0) first = index;
			last = index;
		}
		if (first < 0) first = last = fallback;
		var start = _noticeLayout[first];
		int from = start.Number + (start.Row.Header ? 1 : 0);
		int to = Math.Max(from, _noticeLayout[last].Number);
		return GlimbarLocalization.TranslateFormat("{0}-{1} of {2}, scroll for more", from, to, _noticeLayout[^1].Number);
	}

	private string FormatNoticeCount(IReadOnlyList<NoticeEntry> entries)
	{
		int unread = entries.Count(entry => entry.At > _noticesSeenThrough);
		if (entries.Count == 1)
			return GlimbarLocalization.Translate(unread > 0 ? "1 notice · 1 new" : "1 notice");
		return unread > 0 ? GlimbarLocalization.TranslateFormat("{0} notices · {1} new", entries.Count, unread)
			: GlimbarLocalization.TranslateFormat("{0} notices", entries.Count);
	}
}
