using System.Collections.Generic;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly Dictionary<TaskbarOverlayController, TrayHoverTracker> _trayHoverTrackers = new();
	private readonly Dictionary<TaskbarOverlayController, TrayPopupWatcher> _trayPopupWatchers = new();
	private readonly TrayHoverTracker _flyoutTrayHoverTracker = new();

	private void RelayFlyoutTrayHover(FlyoutHover hover)
	{
		SKRectI bounds = new SKRectI(hover.Cell.Left, hover.Cell.Top, hover.Cell.Right, hover.Cell.Bottom);
		TrayHoverTransition transition = hover.Phase == FlyoutHoverPhase.Leave
			? _flyoutTrayHoverTracker.Update(null, default, 0, 0, System.Environment.TickCount64)
			: _flyoutTrayHoverTracker.Update(hover.Key, bounds, hover.CursorX, hover.CursorY, System.Environment.TickCount64);
		ApplyTrayHoverTransition(transition);
	}

	private void ResetFlyoutTrayHover()
	{
		ApplyTrayHoverTransition(_flyoutTrayHoverTracker.Reset());
	}

	private void RelayTrayHover(TaskbarOverlayController bar, bool menuOrFlyoutOpen)
	{
		string? iconId = null;
		int processId = 0;
		SKRectI iconBounds = default;
		int slotIndex = bar.GetHoveredSlotIndex();
		if (!menuOrFlyoutOpen && bar.IsVisibleOrRevealing() && slotIndex >= 0
			&& GetTaskbarScene(bar) is { } scene)
		{
			TaskbarSlot slot = bar.GetSlot(slotIndex);
			if (slot.Kind == TaskbarSlotKind.Tray && slot.Index >= 0 && slot.Index < scene.Tray.Count)
			{
				TrayIconState tray = scene.Tray[slot.Index];
				iconId = tray.Id;
				processId = tray.ProcessId;
				iconBounds = bar.GetSlotBounds(slotIndex);
			}
		}
		if (iconId == null && _trayHoverTrackers.TryGetValue(bar, out TrayHoverTracker? existing)
			&& existing.ActiveId == null && !_trayPopupWatchers.ContainsKey(bar))
		{
			return;
		}
		if (!_trayHoverTrackers.TryGetValue(bar, out TrayHoverTracker? tracker))
		{
			if (iconId == null)
			{
				return;
			}
			tracker = new TrayHoverTracker();
			_trayHoverTrackers[bar] = tracker;
		}
		if (iconId == null)
		{
			_trayPopupWatchers.Remove(bar);
		}
		Win32NativeApi.GetCursorPos(out PixelPoint cursor);
		TrayHoverTransition transition = tracker.Update(iconId, iconBounds, cursor.X, cursor.Y, System.Environment.TickCount64);
		if (transition.LeaveId != null)
		{
			if (_trayPopupWatchers.Remove(bar))
			{
				bar.NeedsRedraw = true;
			}
		}
		if (transition.EnterId != null)
		{
			if (processId > 0)
			{
				_trayPopupWatchers[bar] = new TrayPopupWatcher(processId);
			}
			else
			{
				_trayPopupWatchers.Remove(bar);
			}
			bar.NeedsRedraw = true;
		}
		else if (_trayPopupWatchers.TryGetValue(bar, out TrayPopupWatcher? watcher))
		{
			bool wasOpen = watcher.HasPopup;
			bool isOpen = watcher.Poll();
			if (isOpen != wasOpen)
			{
				bar.NeedsRedraw = true;
				if (TaskbarActivator.LoopDebugEnabled)
				{
					AppLogger.Log($"Taskbar: tray app popup {(isOpen ? "shown" : "closed")} for {iconId ?? tracker.ActiveId}");
				}
			}
		}
		ApplyTrayHoverTransition(transition);
	}

	private bool IsTrayPopupShown(TaskbarOverlayController bar)
	{
		return _trayPopupWatchers.TryGetValue(bar, out TrayPopupWatcher? watcher) && watcher.HasPopup;
	}

	private void ReleaseAllTrayHover()
	{
		foreach (TrayHoverTracker tracker in _trayHoverTrackers.Values)
		{
			ApplyTrayHoverTransition(tracker.Reset());
		}
		_trayHoverTrackers.Clear();
		_trayPopupWatchers.Clear();
	}

	private void ApplyTrayHoverTransition(TrayHoverTransition transition)
	{
		TaskbarShellHost? shellHost = _taskbarShellHost;
		if (shellHost == null)
		{
			return;
		}
		if (transition.LeaveId is { } leaveId)
		{
			shellHost.DispatchTrayHoverLeave(leaveId, transition.LeaveBounds, transition.LeaveX, transition.LeaveY);
		}
		if (transition.EnterId is { } enterId)
		{
			shellHost.DispatchTrayHoverEnter(enterId, transition.EnterBounds, transition.EnterX, transition.EnterY);
		}
		if (transition.MoveId is { } moveId)
		{
			shellHost.DispatchTrayHoverMove(moveId, transition.MoveBounds, transition.MoveX, transition.MoveY);
		}
	}
}
