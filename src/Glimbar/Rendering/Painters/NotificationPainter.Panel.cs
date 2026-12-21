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
	private readonly record struct NoticeLayoutTemplate(NoticeRow Row, NoticeEntry Entry, float TargetHeight,
		float StackDepth, OpenNotice? Details, int Number);
	private readonly record struct OpenNotice(IReadOnlyList<string> Title, IReadOnlyList<string> Body, float Height);
	internal readonly record struct NoticeLayoutKey(
		IReadOnlyList<NoticeEntry> Entries, int EntryCount, NoticeEntry? OpenEntry, string? OpenTimeLabel,
		float Width, float Height, bool ReduceMotion, bool ClockTime,
		SKFont BodyFont, SKFont CaptionFont, SKFont MonoFont, string Language)
	{
		internal bool Matches(in NoticeLayoutKey other) =>
			ReferenceEquals(Entries, other.Entries) && EntryCount == other.EntryCount &&
			ReferenceEquals(OpenEntry, other.OpenEntry) &&
			string.Equals(OpenTimeLabel, other.OpenTimeLabel, StringComparison.Ordinal) &&
			Width == other.Width && Height == other.Height &&
			ReduceMotion == other.ReduceMotion && ClockTime == other.ClockTime &&
			ReferenceEquals(BodyFont, other.BodyFont) && ReferenceEquals(CaptionFont, other.CaptionFont) &&
			ReferenceEquals(MonoFont, other.MonoFont) &&
			string.Equals(Language, other.Language, StringComparison.Ordinal);
	}
	internal readonly record struct NoticeCountKey(
		IReadOnlyList<NoticeEntry> Entries, int EntryCount, DateTimeOffset SeenThrough, string Language)
	{
		internal bool Matches(in NoticeCountKey other) =>
			ReferenceEquals(Entries, other.Entries) && EntryCount == other.EntryCount &&
			SeenThrough == other.SeenThrough &&
			string.Equals(Language, other.Language, StringComparison.Ordinal);
	}
	private readonly List<NoticeLayout> _noticeLayout = [];
	private readonly List<NoticeLayoutTemplate> _noticeLayoutTemplates = [];
	private readonly List<string> _noticeRowKeys = [];
	private readonly List<int> _noticeRowFronts = [];
	private readonly List<bool> _noticeRowExpanded = [];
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
	private bool _noticeLayoutValid;
	private bool _noticeLayoutMeasured;
	private bool _noticeLayoutAnimating;
	private NoticeLayoutKey _noticeLayoutKey;
	private float _noticeLayoutContentHeight;
	private bool _noticeCountValid;
	private NoticeCountKey _noticeCountKey;
	private string _noticeCountText = "";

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
		_truncatedNotices.Clear();
		_collapsedNoticeStacks.Clear();
		_noticeScrollTrack = SKRect.Empty;
		if (content.Notices.Count == 0)
		{
			_noticeLayout.Clear();
			_noticeLayoutValid = false;
			_noticeLayoutMeasured = false;
			_noticeLayoutAnimating = false;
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
		NoticeLayoutKey layoutKey = GetNoticeLayoutKey(content, viewport);
		if (!NoticeLayoutMatches(in layoutKey, content))
			RebuildNoticeLayout(content, viewport, in layoutKey);
		if (!_noticeLayoutMeasured || _noticeLayoutAnimating)
			LayoutNoticeRows();
		return _noticeLayoutContentHeight;
	}

	private bool NoticeLayoutMatches(in NoticeLayoutKey layoutKey, PanelContent content)
	{
		if (!_noticeLayoutValid || !_noticeLayoutKey.Matches(in layoutKey))
		{
			return false;
		}
		for (int index = 0; index < content.Notices.Count; index++)
		{
			NoticeEntry entry = content.Notices[index];
			string key = entry.GroupKey;
			if (!string.Equals(_noticeRowKeys[index], key, StringComparison.Ordinal))
				return false;
			int front = content.NoticeFronts is not null && content.NoticeFronts.TryGetValue(key, out int position) ? position : 0;
			bool expanded = content.NoticeExpanded?.Contains(key) ?? false;
			if (front != _noticeRowFronts[index] || expanded != _noticeRowExpanded[index])
				return false;
		}
		return true;
	}

	private NoticeLayoutKey GetNoticeLayoutKey(PanelContent content, SKRect viewport) =>
		// The formatted time label width affects wrapped detail lines and changes at minute boundaries.
		new(content.Notices, content.Notices.Count, content.NoticeOpen,
			content.NoticeOpen is { } open ? FormatNoticeTime(open.At) : null,
			viewport.Width, viewport.Height, ReduceMotion, NoticeClockTime,
			_bodyFont, _captionFont, _monoCaptionFont, GlimbarLocalization.CurrentLanguage.Code);

	private void RebuildNoticeLayout(PanelContent content, SKRect viewport, in NoticeLayoutKey layoutKey)
	{
		_noticeRowKeys.Clear();
		_noticeRowFronts.Clear();
		_noticeRowExpanded.Clear();
		for (int index = 0; index < content.Notices.Count; index++)
		{
			string key = content.Notices[index].GroupKey;
			_noticeRowKeys.Add(key);
			_noticeRowFronts.Add(content.NoticeFronts is not null && content.NoticeFronts.TryGetValue(key, out int position) ? position : 0);
			_noticeRowExpanded.Add(content.NoticeExpanded?.Contains(key) ?? false);
		}
		IReadOnlyList<NoticeRow> rows = NoticeRowBuilder.Build(_noticeRowKeys, content.NoticeFronts, content.NoticeExpanded);
		_noticeLayoutTemplates.Clear();
		int number = 0;
		foreach (NoticeRow row in rows)
		{
			NoticeEntry entry = content.Notices[row.Index];
			OpenNotice? details = !row.Header && ReferenceEquals(entry, content.NoticeOpen)
				? MeasureOpenNotice(entry, viewport.Width, viewport.Height) : null;
			float target = row.Header ? NoticeHeaderHeight : details?.Height ?? NoticeCardHeight;
			float depth = row.Header ? 0 : row.More switch { 0 => 0, 1 => 4, _ => 7 };
			if (!row.Header) number++;
			_noticeLayoutTemplates.Add(new(row, entry, target, depth, details, number));
		}
		if (_noticeHeights.Count > rows.Count * 2)
		{
			var active = new HashSet<NoticeEntry>(_noticeLayoutTemplates.Select(item => item.Entry), ReferenceEqualityComparer.Instance);
			foreach (var entry in _noticeHeights.Keys.Where(entry => !active.Contains(entry)).ToArray())
				_noticeHeights.Remove(entry);
		}
		if (_noticeStackTransitions.Count > rows.Count)
		{
			var keys = rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
			foreach (var key in _noticeStackTransitions.Keys.Where(key => !keys.Contains(key)).ToArray())
				_noticeStackTransitions.Remove(key);
		}
		_noticeLayoutKey = layoutKey;
		_noticeLayoutValid = true;
		_noticeLayoutMeasured = false;
		_noticeLayoutAnimating = false;
	}

	private void LayoutNoticeRows()
	{
		_noticeLayout.Clear();
		float top = 0f;
		float targetHeight = 0f;
		bool animating = false;
		foreach (NoticeLayoutTemplate template in _noticeLayoutTemplates)
		{
			float height = template.Row.Header ? template.TargetHeight : AnimateNoticeHeight(template.Entry, template.TargetHeight);
			if (!template.Row.Header && MathF.Abs(height - template.TargetHeight) > 0.01f)
				animating = true;
			_noticeLayout.Add(new(template.Row, template.Entry, top, height, template.StackDepth, template.Details, template.Number));
			top += height + template.StackDepth + NoticeGap;
			targetHeight += template.TargetHeight + template.StackDepth + NoticeGap;
		}
		// Drag geometry uses final heights so the thumb stays under the pointer during expansion.
		_noticeLayoutContentHeight = top - NoticeGap;
		NoticeScrollMetrics = (targetHeight - NoticeGap, _noticeLayoutKey.Height);
		_noticeLayoutAnimating = animating;
		_noticeLayoutMeasured = true;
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
		NoticeCountKey key = new(entries, entries.Count, _noticesSeenThrough, GlimbarLocalization.CurrentLanguage.Code);
		if (_noticeCountValid && _noticeCountKey.Matches(in key))
		{
			return _noticeCountText;
		}
		int unread = 0;
		for (int index = 0; index < entries.Count; index++)
			if (!entries[index].Read && entries[index].At > _noticesSeenThrough)
				unread++;
		string text;
		if (entries.Count == 1)
			text = GlimbarLocalization.Translate(unread > 0 ? "1 notice · 1 new" : "1 notice");
		else
			text = unread > 0 ? GlimbarLocalization.TranslateFormat("{0} notices · {1} new", entries.Count, unread)
				: GlimbarLocalization.TranslateFormat("{0} notices", entries.Count);
		_noticeCountKey = key;
		_noticeCountText = text;
		_noticeCountValid = true;
		return text;
	}

	private void InvalidateNoticeCaches()
	{
		_noticeLayoutValid = false;
		_noticeLayoutMeasured = false;
		_noticeLayoutAnimating = false;
		_noticeLayout.Clear();
		_noticeLayoutTemplates.Clear();
		_noticeCountValid = false;
	}
}
