using System;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarWindowPlacer(string panelName, string anchorName, Func<nint, bool> matchesWindow,
	bool alignToHorizontalSlot, bool restoreOriginalPosition = false)
{
	private const long _sessionTimeoutMs = 3000L;

	private const int _maxAdjustAttempts = 4;

	private const int _logAttemptLimit = 60;

	private long _sessionStartTicks;

	private bool _targetSeen;

	private nint _targetWindow;

	private int _adjustAttempts;

	private SKRectI? _barBounds;

	private bool? _barOnLeft;

	private nint _barMonitor;

	private NativeRect _primaryBarRect;

	private PanelPlace? _cachedPanelPlace;

	private double _dpiScale = 1.0;

	private PanelPlace? _activePanelPlace;

	private int _regionApplyCount;

	private NativeRect? _originalWindowRect;

	private nint _movedWindow;

	public bool IsPlacementActive()
	{
		return _sessionStartTicks != 0;
	}

	public bool ShouldAdjustWindowRegion()
	{
		if (_sessionStartTicks != 0L && _targetSeen)
		{
			if (_cachedPanelPlace.HasValue && _dpiScale > 1.0)
			{
				return _regionApplyCount < 60;
			}
		}
		return false;
	}

	public void BeginPlacement(TaskbarOverlayController? controller, SKRectI barBounds)
	{
		_sessionStartTicks = Environment.TickCount64;
		_targetSeen = false;
		_targetWindow = 0;
		_adjustAttempts = 0;
		_barBounds = null;
		_barOnLeft = null;
		_cachedPanelPlace = null;
		_barMonitor = 0;
		_dpiScale = 1.0;
		_activePanelPlace = null;
		_regionApplyCount = 0;
		if (controller == null)
		{
			return;
		}
		if (GetMonitorRect(controller.GetMonitorHandle()) is NativeRect bounds)
		{
			_primaryBarRect = bounds;
			_barMonitor = controller.GetMonitorHandle();
			if (controller.IsVertical() || alignToHorizontalSlot)
			{
				_barBounds = barBounds;
			}
			if (controller.IsVertical())
			{
				_barOnLeft = controller.IslandSide == IslandSide.Left;
			}
		}
	}

	public bool TryTrackWindow(nint hwnd, long nowTicks)
	{
		if (_sessionStartTicks == 0L)
		{
			return false;
		}
		if (hwnd != 0 && matchesWindow(hwnd))
		{
			_targetSeen = true;
			_targetWindow = hwnd;
			return true;
		}
		if (_targetSeen || nowTicks - _sessionStartTicks > _sessionTimeoutMs)
		{
			_sessionStartTicks = 0L;
		}
		return false;
	}

	public void ExpireSession(long nowTicks)
	{
		if (_sessionStartTicks != 0L && !_targetSeen && nowTicks - _sessionStartTicks > _sessionTimeoutMs)
		{
			_sessionStartTicks = 0L;
		}
		if (_sessionStartTicks == 0L && _movedWindow != 0 && HasVisibleRegion(_movedWindow))
		{
			RestoreOriginalPosition();
		}
	}

	public void RestoreOriginalPosition()
	{
		if (_originalWindowRect is not { } originalBounds || _movedWindow == 0)
		{
			return;
		}
		nint windowHandle = _movedWindow;
		_originalWindowRect = null;
		_movedWindow = 0;
		if (Win32NativeApi.GetWindowRect(windowHandle, out NativeRect currentBounds) && (currentBounds.Left != originalBounds.Left || currentBounds.Top != originalBounds.Top))
		{
			uint noSizeFlag = ((currentBounds.Right - currentBounds.Left == originalBounds.Right - originalBounds.Left) ? 1u : 0u);
			if (Win32NativeApi.SetWindowPos(windowHandle, 0, originalBounds.Left, originalBounds.Top, originalBounds.Right - originalBounds.Left, originalBounds.Bottom - originalBounds.Top, noSizeFlag | 4 | 0x10))
			{
				AppLogger.Log($"{panelName}: put back where Windows had it, {currentBounds.Left} -> {originalBounds.Left}");
			}
			else
			{
				AppLogger.Log($"{panelName}: could not be put back where Windows had it (error {Marshal.GetLastWin32Error()})");
			}
		}
	}

	private static bool HasVisibleRegion(nint hwnd)
	{
		if (Win32NativeApi.IsWindowVisible(hwnd))
		{
			if (Win32NativeApi.DwmGetWindowAttribute(hwnd, 14u, out var cloaked, 4) == 0)
			{
				return cloaked != 0;
			}
			return false;
		}
		return true;
	}

	public NativeRect AdjustPanelBoundsAndRegion(nint windowHandle, NativeRect windowBounds)
	{
		NativeRect bounds = TranslateForBar(windowHandle, windowBounds);
		if (windowHandle == _targetWindow && ShouldAdjustWindowRegion())
		{
			ApplyRegion(windowHandle, bounds);
		}
		return bounds;
	}

	private void ApplyRegion(nint hwnd, NativeRect rect)
	{
		if (GetWindowRgnBox(hwnd, out var bounds) == 0)
		{
			return;
		}
		PanelPlace? expandedRegion = TaskbarPanelLayout.GetExpandedWindowRegion(
			ToPanelPlace(bounds), _activePanelPlace, rect.Right - rect.Left, rect.Bottom - rect.Top, _dpiScale);
		if (expandedRegion is not { } regionBounds)
		{
			return;
		}
		nint regionHandle = CreateRectRgn(regionBounds.Left, regionBounds.Top, regionBounds.Right, regionBounds.Bottom);
		if (regionHandle == 0)
		{
			return;
		}
		_regionApplyCount++;
		if (SetWindowRgn(hwnd, regionHandle, true) == 0)
		{
			DeleteObject(regionHandle);
			_regionApplyCount = 60;
			AppLogger.Log($"{panelName}: the part of it that shows could not be set (error {Marshal.GetLastWin32Error()})");
			return;
		}
		_activePanelPlace = regionBounds;
		if (_regionApplyCount is 1 or _logAttemptLimit)
		{
			AppLogger.Log($"{panelName}: shown whole, ({bounds.Left},{bounds.Top})-({bounds.Right},{bounds.Bottom}) -> ({regionBounds.Left},{regionBounds.Top})-({regionBounds.Right},{regionBounds.Bottom}) ({_regionApplyCount})");
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowRgnBox")]
	private static extern int GetWindowRgnBox(nint windowHandle, out NativeRect regionBox);

	[DllImport("user32.dll", EntryPoint = "SetWindowRgn", SetLastError = true)]
	private static extern int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

	[DllImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeleteObject(nint gdiObject);

	private NativeRect TranslateForBar(nint hwnd, NativeRect rect)
	{
		if (_sessionStartTicks == 0L || hwnd != _targetWindow || _barMonitor == 0 || _adjustAttempts >= 4)
		{
			return rect;
		}
		if (!TaskbarPanelLayout.IsLargeEnoughForPlacement(ToPanelPlace(rect)))
		{
			return rect;
		}
		if (ComputePanelPlace(hwnd, rect) is { } mappedBounds)
		{
			return MoveToPanel(hwnd, rect, mappedBounds);
		}
		if (_barBounds is { } anchor)
		{
			int panelWidth = rect.Right - rect.Left;
			bool? barOnLeft = _barOnLeft;
			int? targetLeft;
			if (barOnLeft.HasValue)
			{
				targetLeft = TaskbarPanelLayout.GetPanelLeftBesideBar(
					rect.Left, panelWidth, barOnLeft.Value, anchor.Left, anchor.Right, _primaryBarRect.Left, _primaryBarRect.Right);
			}
			else
			{
				targetLeft = TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(
					rect.Left, panelWidth, anchor.Left, anchor.Right, _primaryBarRect.Left, _primaryBarRect.Right);
			}
			if (targetLeft is int left)
			{
				_adjustAttempts++;
				barOnLeft = _barOnLeft;
				string placement;
				if (barOnLeft.HasValue)
				{
					placement = ((barOnLeft != true) ? "beside the right bar's" : "beside the left bar's");
				}
				else
				{
					placement = "over the bar's";
				}
				if (!Win32NativeApi.SetWindowPos(hwnd, 0, left, rect.Top, 0, 0, 21u))
				{
					_adjustAttempts = 4;
					AppLogger.Log($"{panelName}: could not be moved {placement} {anchorName} (error {Marshal.GetLastWin32Error()})");
					return rect;
				}
				if (restoreOriginalPosition && _movedWindow == 0)
				{
					_originalWindowRect = rect;
					_movedWindow = hwnd;
				}
				AppLogger.Log($"{panelName}: moved {placement} {anchorName}, {rect.Left} -> {left} (slot {anchor.Left}..{anchor.Right}, move {_adjustAttempts})");
				return new NativeRect
				{
					Left = left,
					Top = rect.Top,
					Right = left + panelWidth,
					Bottom = rect.Bottom
				};
			}
			return rect;
		}
		return rect;
	}

	private PanelPlace? ComputePanelPlace(nint hwnd, NativeRect rect)
	{
		nint monitorHandle = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		if (monitorHandle == _barMonitor)
		{
			if (_cachedPanelPlace is { } placement)
			{
				if (rect.Right - rect.Left != placement.Right - placement.Left || rect.Bottom - rect.Top != placement.Bottom - placement.Top)
				{
					return placement;
				}
			}
			return null;
		}
		if (monitorHandle != 0)
		{
			NativeRect? bounds = GetMonitorRect(monitorHandle);
			if (bounds.HasValue)
			{
				NativeRect sourceMonitor = bounds.Value;
				bounds = GetMonitorRect(_barMonitor);
				if (bounds.HasValue)
				{
					_primaryBarRect = bounds.Value;
					double sourceDpiScale = GetDpiScale(monitorHandle);
					double targetDpiScale = GetDpiScale(_barMonitor);
					_dpiScale = targetDpiScale / sourceDpiScale;
					return TaskbarPanelLayout.MapPanelToMonitor(
						ToPanelPlace(rect), ToPanelPlace(sourceMonitor), sourceDpiScale, ToPanelPlace(_primaryBarRect), targetDpiScale);
				}
			}
		}
		return null;
	}

	private NativeRect MoveToPanel(nint hwnd, NativeRect rect, PanelPlace place)
	{
		int panelWidth = place.Right - place.Left;
		SKRectI? barBounds = _barBounds;
		bool? barOnLeft = _barOnLeft;
		int? targetLeft;
		if (barBounds.HasValue)
		{
			SKRectI anchor = barBounds.GetValueOrDefault();
			if (barOnLeft.HasValue)
			{
				targetLeft = TaskbarPanelLayout.GetPanelLeftBesideBar(
					place.Left, panelWidth, barOnLeft.Value, anchor.Left, anchor.Right, _primaryBarRect.Left, _primaryBarRect.Right);
			}
			else
			{
				targetLeft = TaskbarPanelLayout.GetPanelLeftCenteredOnSlot(
					place.Left, panelWidth, anchor.Left, anchor.Right, _primaryBarRect.Left, _primaryBarRect.Right);
			}
		}
		else
		{
			targetLeft = null;
		}
		int left = targetLeft ?? place.Left;
		_adjustAttempts++;
		if (!Win32NativeApi.SetWindowPos(hwnd, 0, left, place.Top, panelWidth, place.Bottom - place.Top, 20u))
		{
			_adjustAttempts = 4;
			AppLogger.Log($"{panelName}: could not be taken to the bar's screen (error {Marshal.GetLastWin32Error()})");
			return rect;
		}
		if (restoreOriginalPosition && _movedWindow == 0)
		{
			_originalWindowRect = rect;
			_movedWindow = hwnd;
		}
		_cachedPanelPlace = place with { Left = left, Right = left + panelWidth };
		AppLogger.Log($"{panelName}: taken to the bar's screen, ({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom}) -> ({left},{place.Top})-({left + panelWidth},{place.Bottom}) (move {_adjustAttempts})");
		return new NativeRect
		{
			Left = left,
			Top = place.Top,
			Right = left + panelWidth,
			Bottom = place.Bottom
		};
	}

	private static PanelPlace ToPanelPlace(NativeRect rect)
	{
		return new PanelPlace(rect.Left, rect.Top, rect.Right, rect.Bottom);
	}

	private static NativeRect? GetMonitorRect(nint monitor)
	{
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo))
		{
			return null;
		}
		return monitorInfo.WorkArea;
	}

	private static double GetDpiScale(nint monitor)
	{
		if (Win32NativeApi.GetDpiForMonitor(monitor, 0, out var dpiX, out var _) != 0 || dpiX == 0)
		{
			return 1.0;
		}
		return (double)dpiX / 96.0;
	}
}
