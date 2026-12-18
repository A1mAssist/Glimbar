using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;
using Glimbar.Configuration;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private string? _trayDragId;

	private void BindTaskbarOrdering(TaskbarOverlayController overlay)
	{
		overlay.AppReorderRequested += (key, beforeKey) => MoveTaskbarApp(overlay, key, beforeKey);
		overlay.TrayDragStarted += id =>
		{
			_trayDragId = id;
			IslandWindowHost.PopupWindows.BeginExternalDrag(id);
		};
		overlay.TrayDragMoved += (id, point) => UpdateBarTrayDrag(overlay, id, point);
		overlay.TrayDragEnded += (id, point, cancelled) => FinishBarTrayDrag(overlay, id, point, cancelled);
	}

	private void UpdateBarTrayDrag(TaskbarOverlayController bar, string id, PixelPoint point)
	{
		if (_trayDragId != id) return;
		var drop = bar.FindTrayDrop(point, allowHide: true, excludeKey: id);
		bar.SetTrayDragPreview(id, point, drop.Zone != TaskbarTrayDropZone.None,
			drop.Zone == TaskbarTrayDropZone.Hidden, drop.BeforeKey);
		IslandWindowHost.PopupWindows.UpdateExternalDrag(id, point);
	}

	private void FinishBarTrayDrag(TaskbarOverlayController bar, string id, PixelPoint point, bool cancelled)
	{
		if (_trayDragId != id) return;
		_trayDragId = null;
		bar.ClearTrayDragPreview();
		var drop = bar.FindTrayDrop(point, allowHide: true, excludeKey: id);
		FlyoutDropResult hidden = default;
		if (!cancelled && drop.Zone == TaskbarTrayDropZone.None) hidden = IslandWindowHost.PopupWindows.Resolve(id, point);
		IslandWindowHost.PopupWindows.EndExternal();
		if (cancelled) return;
		if (drop.Zone == TaskbarTrayDropZone.Hidden)
		{
			SetTrayIconVisibility(bar, id, false);
		}
		else if (drop.Zone == TaskbarTrayDropZone.Bar)
		{
			MoveTrayIcon(bar, id, true, drop.BeforeKey);
		}
		else if (hidden.Inside)
		{
			MoveTrayIcon(bar, id, false, hidden.BeforeKey);
		}
	}

	private void UpdateFlyoutTrayDrag(FlyoutDragEvent drag)
	{
		if (_openIconFlyout is not { Kind: IconFlyoutKind.TrayIcons } flyout) return;
		if (drag.Phase == FlyoutDragPhase.Start)
		{
			_trayDragId = drag.Key;
			return;
		}
		if (_trayDragId != drag.Key) return;
		if (drag.Phase == FlyoutDragPhase.Move)
		{
			if (drag.Inside) flyout.Bar.ClearTrayDragPreview();
			else
			{
				var drop = flyout.Bar.FindTrayDrop(drag.Point, allowHide: true, excludeKey: drag.Key);
				flyout.Bar.SetTrayDragPreview(drag.Key, drag.Point, drop.Zone != TaskbarTrayDropZone.None,
					drop.Zone == TaskbarTrayDropZone.Hidden, drop.BeforeKey);
			}
			return;
		}
		_trayDragId = null;
		flyout.Bar.ClearTrayDragPreview();
		if (drag.Phase == FlyoutDragPhase.End)
		{
			if (drag.Inside)
			{
				MoveTrayIcon(flyout.Bar, drag.Key, null, drag.BeforeKey);
			}
			else if (flyout.Bar.FindTrayDrop(drag.Point, allowHide: true, excludeKey: drag.Key) is { } drop)
			{
				if (drop.Zone == TaskbarTrayDropZone.Bar) MoveTrayIcon(flyout.Bar, drag.Key, true, drop.BeforeKey);
				else if (drop.Zone == TaskbarTrayDropZone.Hidden) SetTrayIconVisibility(flyout.Bar, drag.Key, false);
			}
		}
	}

	private void SetTrayIconVisibility(TaskbarOverlayController bar, string id, bool shown)
	{
		if (GetTaskbarScene(bar)?.Tray.FirstOrDefault(icon => icon.Id == id) is not { } source) return;
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			var visibility = new Dictionary<string, bool>(settings.TaskbarTrayVisibility, StringComparer.OrdinalIgnoreCase)
			{ [source.PreferenceKey] = shown };
			return settings with { TaskbarTrayVisibility = visibility };
		});
		InvalidateIsland();
	}

	internal static IReadOnlyList<TrayIconState> ArrangeTrayIcons(IReadOnlyList<TrayIconState> icons, bool all,
		IReadOnlyList<string> order, IReadOnlyDictionary<string, bool> visibility)
	{
		if (order.Count == 0 && visibility.Count == 0 && !all) return icons;
		var sorted = order.Count == 0 ? icons : TaskbarSlotSorter.OrderByKeySequence(icons, icon => icon.PreferenceKey, order);
		return sorted.Select(icon => icon with
		{ Shown = visibility.TryGetValue(icon.PreferenceKey, out bool shown) ? shown : all || icon.Shown }).ToArray();
	}

	private void MoveTaskbarApp(TaskbarOverlayController bar, string key, string? beforeKey)
	{
		if (GetTaskbarScene(bar) is not { } scene || !scene.Apps.Any(app => app.AppKey == key)) return;
		string[] current = scene.Apps.Select(app => app.AppKey).ToArray();
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			var order = TaskbarIconOrder.MoveBefore(settings.TaskbarAppOrder, current, key, beforeKey);
			return settings with
			{
				TaskbarAppOrder = order,
				TaskbarPins = TaskbarSlotSorter.OrderByKeySequence(settings.TaskbarPins ?? TaskbarPinStore.ReadPins(),
					TaskbarPinStore.GetFirstPinnedAppKey, order)
			};
		});
		InvalidateIsland();
	}

	private void MoveTrayIcon(TaskbarOverlayController bar, string id, bool? shown, string? beforeId)
	{
		if (GetTaskbarScene(bar) is not { } scene || scene.Tray.FirstOrDefault(icon => icon.Id == id) is not { } source) return;
		string? beforeKey = beforeId == null ? null : scene.Tray.FirstOrDefault(icon => icon.Id == beforeId)?.PreferenceKey;
		if (beforeId != null && beforeKey == null) return;
		string[] current = scene.Tray.Select(icon => icon.PreferenceKey).ToArray();
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			var visibility = shown is bool show
				? new Dictionary<string, bool>(settings.TaskbarTrayVisibility, StringComparer.OrdinalIgnoreCase) { [source.PreferenceKey] = show }
				: settings.TaskbarTrayVisibility;
			return settings with
			{
				TaskbarTrayOrder = TaskbarIconOrder.MoveBefore(settings.TaskbarTrayOrder, current, source.PreferenceKey, beforeKey),
				TaskbarTrayVisibility = visibility
			};
		});
		InvalidateIsland();
	}
}
