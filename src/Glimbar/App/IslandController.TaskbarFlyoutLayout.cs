using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void UpdateTaskbarFlyoutExclusion(double nowSeconds, (int X, int Y)? flyout)
	{
		_taskbarExclusionRects.Clear();
		bool anyFullscreen = false;
		foreach (TaskbarOverlayController item in GetTaskbarOverlays())
		{
			if (item.UsesHorizontalAutoHide())
			{
				_taskbarExclusionRects.Add((item.MonitorBounds, item.GetExpandedThicknessPixels()));
			}
			anyFullscreen |= item.IsFullscreen();
		}
		bool force = !flyout.HasValue && !anyFullscreen;
		if (_taskbarExclusionStateReady && force == _taskbarExclusionForce && nowSeconds < _nextTaskbarExclusionCheckAt
			&& SameTaskbarRooms(_appliedTaskbarExclusionRects, _taskbarExclusionRects))
		{
			return;
		}
		_appliedTaskbarExclusionRects.Clear();
		_appliedTaskbarExclusionRects.AddRange(_taskbarExclusionRects);
		_taskbarExclusionStateReady = true;
		_taskbarExclusionForce = force;
		_nextTaskbarExclusionCheckAt = nowSeconds + 1.0;
		_taskbarWorkAreaBroker.UpdateRooms(_taskbarExclusionRects, force);
	}

	private static bool SameTaskbarRooms(List<(NativeRect Screen, int Height)> left, List<(NativeRect Screen, int Height)> right)
	{
		if (left.Count != right.Count)
			return false;
		for (int index = 0; index < left.Count; index++)
		{
			NativeRect first = left[index].Screen, second = right[index].Screen;
			if (left[index].Height != right[index].Height || first.Left != second.Left || first.Top != second.Top
				|| first.Right != second.Right || first.Bottom != second.Bottom)
				return false;
		}
		return true;
	}

	private bool IsFlyoutRegionAdjustmentActive()
	{
		if (!_quickSettingsWindowPlacer.ShouldAdjustWindowRegion())
		{
			return _notificationCenterWindowPlacer.ShouldAdjustWindowRegion();
		}
		return true;
	}

	private static bool IsWindowTitleMatch(nint windowHandle, string title)
	{
		int length = Math.Max(0, Win32NativeApi.GetClassName(windowHandle, WindowTitleBuffer, WindowTitleBuffer.Length));
		return new ReadOnlySpan<char>(WindowTitleBuffer, 0, length).SequenceEqual(title);
	}

	private (int X, int Y)? GetTaskbarFlyoutAnchor(nint foregroundWindow)
	{
		long tickCount = Environment.TickCount64;
		if (foregroundWindow != _lastTaskbarForegroundWindow)
		{
			_lastTaskbarForegroundWindow = foregroundWindow;
			bool notificationCenterTracked = _notificationCenterWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			bool quickSettingsTracked = _quickSettingsWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			_taskbarFlyoutVisible = notificationCenterTracked || quickSettingsTracked ||
				TaskbarActivator.IsTaskbarProcess(foregroundWindow, includeShellHost: true);
		}
		else if (_notificationCenterWindowPlacer.IsPlacementActive() || _quickSettingsWindowPlacer.IsPlacementActive())
		{
			// A fallback can arm a fresh session after the shell window is already in front.
			bool notificationCenterTracked = _notificationCenterWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			bool quickSettingsTracked = _quickSettingsWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			if (notificationCenterTracked || quickSettingsTracked)
			{
				_taskbarFlyoutVisible = true;
			}
		}
		_quickSettingsWindowPlacer.ExpireSession(tickCount);
		_notificationCenterWindowPlacer.ExpireSession(tickCount);
		if (_taskbarFlyoutVisible && Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect flyoutBounds))
		{
			flyoutBounds = _notificationCenterWindowPlacer.AdjustPanelBoundsAndRegion(foregroundWindow, _quickSettingsWindowPlacer.AdjustPanelBoundsAndRegion(foregroundWindow, flyoutBounds));
			_taskbarFlyoutAnchor = ((flyoutBounds.Left + flyoutBounds.Right) / 2, (flyoutBounds.Top + flyoutBounds.Bottom) / 2);
			_taskbarFlyoutAnchorAt = tickCount;
			return _taskbarFlyoutAnchor;
		}
		if (tickCount - _taskbarFlyoutAnchorAt >= 400)
		{
			return null;
		}
		return _taskbarFlyoutAnchor;
	}

	private static bool RectContainsPoint(NativeRect rect, (int X, int Y) point)
	{
		if (point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top)
		{
			return point.Y < rect.Bottom;
		}
		return false;
	}

	private static (bool InFront, bool Kept) CheckTaskbarBarForeground(TaskbarOverlayController bar, nint foregroundWindow)
	{
		NativeRect monitorBounds = bar.MonitorBounds;
		if (foregroundWindow != 0 && Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect foregroundBounds))
		{
			int length = Win32NativeApi.GetClassName(foregroundWindow, WindowClassBuffer, WindowClassBuffer.Length);
			ReadOnlySpan<char> windowClass = WindowClassBuffer.AsSpan(0, Math.Max(0, length));
			bool isDesktop = windowClass is "Progman" or "WorkerW";
			bool isShellWindow = isDesktop || windowClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
			if (!isShellWindow && RectsOverlap(foregroundBounds, monitorBounds) && !ForegroundWindowWatcher.HasMaximizedWindowFrame(foregroundWindow))
			{
				bar.LastOverlappingWindow = foregroundWindow;
				return (InFront: true, Kept: false);
			}
			if (isDesktop || foregroundBounds.Left >= monitorBounds.Right || foregroundBounds.Right <= monitorBounds.Left || foregroundBounds.Top >= monitorBounds.Bottom || foregroundBounds.Bottom <= monitorBounds.Top)
			{
				nint lastOverlappingWindow = bar.LastOverlappingWindow;
				if (lastOverlappingWindow != 0 && Win32NativeApi.IsWindowVisible(lastOverlappingWindow) && !Win32NativeApi.IsIconic(lastOverlappingWindow) && Win32NativeApi.GetWindowRect(lastOverlappingWindow, out NativeRect lastBounds) && RectsOverlap(lastBounds, monitorBounds) && !ForegroundWindowWatcher.HasMaximizedWindowFrame(lastOverlappingWindow))
				{
					return (InFront: false, Kept: !TopmostWindowPlacement.IsDesktopAboveWindow(lastOverlappingWindow));
				}
			}
		}
		bar.LastOverlappingWindow = (nint)0;
		return (InFront: false, Kept: false);
	}

	private static bool RectsOverlap(NativeRect first, NativeRect second)
	{
		return global::Glimbar.Core.Common.WindowStyleFlags.AreRectsNearlyEqual(first.Left, first.Top, first.Right, first.Bottom, second.Left, second.Top, second.Right, second.Bottom);
	}
}
