using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private static Hit GetNoticeHit(IslandWindow window)
	{
		if (window.PanelController.CurrentPanel != CardPanel.Notifications ||
			window.Renderer.Pointer is not { } pointer)
			return default;

		return window.Renderer.HitTest(pointer.X, pointer.Y);
	}

	private NoticeEntry? GetHoveredNotice()
	{
		foreach (var window in _islandWindows)
		{
			var hit = GetNoticeHit(window);
			if (hit.Kind is IslandHit.NoticeItem or IslandHit.NoticeRemove or IslandHit.NoticeOpen or IslandHit.NoticeIcon
				&& _noticeGroups.At(hit.Index) is { } entry)
				return entry;
		}
		return null;
	}

	private bool ScrollNoticeGroup(IslandWindow window, int delta)
	{
		var hit = GetNoticeHit(window);
		if (hit.Kind is not (IslandHit.NoticeItem or IslandHit.NoticeIcon or IslandHit.NoticeStackPrevious or IslandHit.NoticeStackNext)
			|| _noticeGroups.At(hit.Index) is not { } entry || !window.Renderer.IsCollapsedNoticeStack(entry))
			return false;

		// A partial step still belongs to the hovered stack. Do not scroll the panel behind it.
		MoveNoticeStack(entry, _noticeGroups.ConsumeWheelDelta(delta));
		return true;
	}

	private void MoveNoticeStack(NoticeEntry entry, int steps)
	{
		if (_noticeGroups.Move(entry, steps))
		{
			_selectedNotice = null;
			InvalidateIsland();
		}
	}

	private void HandleNoticeClick(IslandWindow window, Hit hit)
	{
		if (_noticeGroups.At(hit.Index) is not { } entry)
			return;

		switch (hit.Kind)
		{
			case IslandHit.NoticeItem:
				ToggleNoticeDetails(window.Renderer, entry);
				break;
			case IslandHit.NoticeIcon:
			case IslandHit.NoticeOpen:
				ActivateNotice(entry);
				break;
			case IslandHit.NoticeRemove:
				RemoveNotice(entry);
				break;
			case IslandHit.NoticeStackPrevious:
			case IslandHit.NoticeStackNext:
				MoveNoticeStack(entry, hit.Kind == IslandHit.NoticeStackPrevious ? -1 : 1);
				break;
			case IslandHit.NoticeStackCollapse:
				_noticeGroups.Collapse(entry);
				_selectedNotice = null;
				break;
		}
	}

	private void RemoveNotice(NoticeEntry entry)
	{
		if (ReferenceEquals(entry, _selectedNotice))
			_selectedNotice = null;
		_noticeQueue.Remove(entry);
	}

	private void ToggleNoticeDetails(IslandRenderer renderer, NoticeEntry entry)
	{
		if (renderer.IsCollapsedNoticeStack(entry))
		{
			_noticeGroups.Expand(entry);
			_selectedNotice = null;
		}
		else if (ReferenceEquals(entry, _selectedNotice))
		{
			_selectedNotice = null;
		}
		else if (renderer.HasTruncatedNoticeText(entry))
		{
			_selectedNotice = entry;
			_noticeScrollOffset = renderer.GetExpandedNoticeOffset(entry, _noticeScrollOffset) ?? _noticeScrollOffset;
		}
		else
		{
			ActivateNotice(entry);
		}
	}

	private static void ActivateNotice(NoticeEntry entry)
	{
		if (entry.Action is { } onClick)
			onClick();
		else
			NotificationListenerService.OpenSourceApp(entry.Item);
	}
}
