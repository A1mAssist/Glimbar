using System.Collections.Generic;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Glimbar.Core.Clipboard;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static IReadOnlyList<NoticeRow> BuildNoticeRows(PanelContent content)
	{
		var keys = new string[content.Notices.Count];
		for (int i = 0; i < keys.Length; i++)
			keys[i] = content.Notices[i].GroupKey;
		return NoticeRowBuilder.Build(keys, content.NoticeFronts, content.NoticeExpanded);
	}

	private void DrawNoticeScrollbar(SKCanvas canvas, SKRect bounds, float offset, float contentHeight, float opacity, SKPoint? pointer, bool dragging)
	{
		_noticeScrollTrack = new SKRect(bounds.Right + 5f, bounds.Top + 4f, bounds.Right + 8f, bounds.Bottom - 4f);
		SKRect hit = new SKRect(bounds.Right + 1f, bounds.Top, bounds.Right + 13f, bounds.Bottom);
		float hover = GetHitAlpha(IslandHit.NoticeScrollbar, dragging || IsPointInRect(pointer, hit));
		ScrollThumb thumb = ScrollGeometry.GetThumb(offset, contentHeight, bounds.Height, _noticeScrollTrack.Height, 18f);
		float width = 3f + 2f * hover;
		float left = _noticeScrollTrack.MidX - width / 2f;
		if (hover > 0.01f)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * hover * opacity));
			canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(left, _noticeScrollTrack.Top, width, _noticeScrollTrack.Height), width / 2f), _fillPaint);
		}
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((69f + 85f * hover) * opacity));
		canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(left, _noticeScrollTrack.Top + thumb.Start, width, thumb.Length), width / 2f), _fillPaint);
		RegisterHit(IslandHit.NoticeScrollbar, hit);
	}

	public bool HasTruncatedNoticeText(NoticeEntry entry) => _truncatedNotices.Contains(entry);

	public bool IsCollapsedNoticeStack(NoticeEntry entry) => _collapsedNoticeStacks.Contains(entry);

	public float? GetExpandedNoticeOffset(NoticeEntry entry, float offset)
	{
		float viewport = NoticeScrollMetrics.Viewport;
		float top = 0, selectedTop = -1, selectedBottom = 0;
		foreach (var layout in _noticeLayout)
		{
			bool selected = !layout.Row.Header && ReferenceEquals(layout.Entry, entry);
			float height = layout.Row.Header ? NoticeHeaderHeight : NoticeCardHeight;
			if (selected)
			{
				height = MeasureOpenNotice(entry, _noticeViewportWidth, viewport).Height;
				selectedTop = top;
				selectedBottom = top + height + layout.StackDepth;
			}
			top += height + layout.StackDepth + NoticeGap;
		}
		return selectedTop < 0 ? null : ScrollGeometry.EnsureVisible(offset, selectedTop, selectedBottom, top - NoticeGap, viewport);
	}

	public float DragNoticeScroll(float pressY, float pointerY, float initialOffset)
	{
		var (content, viewport) = NoticeScrollMetrics;
		float distance = ToPanelDistance(pointerY - pressY);
		return ScrollGeometry.ApplyDrag(initialOffset, distance, content, viewport, _noticeScrollTrack.Height, 18f);
	}

	public float PageNoticeScroll(float pointerY, float currentOffset)
	{
		if (_noticeScrollTrack.IsEmpty)
			return currentOffset;

		var (content, viewport) = NoticeScrollMetrics;
		float y = ToPanelPoint(0, pointerY).Y - _noticeScrollTrack.Top;
		var thumb = ScrollGeometry.GetThumb(currentOffset, content, viewport, _noticeScrollTrack.Height, 18f);
		if (y < thumb.Start || y > thumb.Start + thumb.Length)
			return ScrollGeometry.Page(currentOffset, y > thumb.Start, content, viewport);
		return ScrollGeometry.ClampOffset(currentOffset, content, viewport);
	}
}
