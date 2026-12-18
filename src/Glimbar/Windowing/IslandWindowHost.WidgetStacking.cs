using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void SetWidgetsHidden(bool hidden)
	{
		if (_widgetsHidden != hidden)
		{
			_widgetsHidden = hidden;
			GetUiDispatcher().BeginInvoke(new Action(UpdateTopmostWindows));
		}
	}

	public static void RefreshWidgetTopmost()
	{
		GetUiDispatcher().BeginInvoke(DispatcherPriority.Background, (Action)(() =>
		{
			foreach (Window value in _widgetWindows.Values)
			{
				KeepWindowTopmost(value);
			}
		}));
	}

	private static void KeepWindowTopmost(Window window)
	{
		if (UseWpfTopmostForWidgets)
		{
			window.Topmost = true;
			return;
		}
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0)
		{
			return;
		}
		if (!TopmostWindowPlacement.IsShowDesktopActive)
		{
			TopmostWindowPlacement.MoveToBottom(handle);
			return;
		}
		string text = TopmostWindowPlacement.PlaceAboveDesktop(handle);
		if (!_topmostLiftLogged)
		{
			AppLogger.Log("Show desktop: a widget lifted: " + text);
		}
		_topmostLiftLogged = true;
	}

	private static void UpdateTopmostWindows()
	{
		if ((_widgetWindows.Count == 0 && !_widgetsHidden) || UseWpfTopmostForWidgets)
		{
			TopmostWindowPlacement.StopShowDesktopWatch();
			return;
		}
		if (!_topmostPlacementHooked)
		{
			_topmostPlacementHooked = true;
			TopmostWindowPlacement.ShowDesktopChanged += (Action<bool>?)delegate
			{
				_topmostLiftLogged = false;
				foreach (Window value in _widgetWindows.Values)
				{
					KeepWindowTopmost(value);
				}
				WidgetVisibilityChanged?.Invoke();
			};
			TopmostWindowPlacement.ShowDesktopTick += () =>
			{
				int correctedCount = 0;
				foreach (Window widgetWindow in _widgetWindows.Values)
				{
					nint handle = new WindowInteropHelper(widgetWindow).Handle;
					if (handle != 0 && !TopmostWindowPlacement.IsAboveDesktop(handle))
					{
						TopmostWindowPlacement.PlaceAboveDesktop(handle);
						correctedCount++;
					}
				}
				if (correctedCount > 0 && !_topmostCorrectionLogged)
				{
					AppLogger.Log($"Show desktop: {correctedCount} widget(s) were under the desktop again and went back over it");
				}
				_topmostCorrectionLogged |= correctedCount > 0;
			};
			TopmostWindowPlacement.ShowDesktopChanged += (bool isTopmostActive) =>
			{
				if (!isTopmostActive)
				{
					_topmostCorrectionLogged = false;
				}
			};
		}
		TopmostWindowPlacement.StartShowDesktopWatch();
	}

	private static void UpdateShellWatcher()
	{
		if (_widgetWindows.Count == 0 || UseWpfTopmostForWidgets)
		{
			ShellWindowWatcher.Stop();
			return;
		}
		if (!_shellWatcherHooked)
		{
			_shellWatcherHooked = true;
			ShellWindowWatcher.WindowShown += ScheduleWindowRefresh;
		}
		ShellWindowWatcher.Start();
	}

	private static void ScheduleWindowRefresh(nint hWnd)
	{
		RefreshOwnedWindows(hWnd);
		DispatcherTimer refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromMilliseconds(500L)
		};
		refreshTimer.Tick += delegate
		{
			refreshTimer.Stop();
			RefreshOwnedWindows(hWnd);
		};
		refreshTimer.Start();
	}

	private static void RefreshOwnedWindows(nint hWnd)
	{
		if (TopmostWindowPlacement.IsShowDesktopActive || UseWpfTopmostForWidgets || !Win32NativeApi.IsWindowVisible(hWnd))
		{
			return;
		}
		foreach (Window value in _widgetWindows.Values)
		{
			nint handle = new WindowInteropHelper(value).Handle;
			if (handle == 0 || !IsWindowBelowWidget(handle, hWnd))
			{
				continue;
			}
			foreach (Window widgetWindow in _widgetWindows.Values)
			{
				KeepWindowTopmost(widgetWindow);
			}
			_topmostLiftCount++;
			if (_topmostLiftCount <= 3 || _topmostLiftCount % 50 == 0)
			{
				AppLogger.Log($"Widgets: a window opened under them ({ShellWindowWatcher.DescribeWindow(hWnd)}); they went back under it ({_topmostLiftCount} this run)");
			}
			break;
		}
	}

	private static bool IsWindowBelowWidget(nint widget, nint candidate) =>
		IsBelowInZOrder(widget, candidate, 4096);

	private static bool IsBelowInZOrder(nint window, nint candidate, int limit)
	{
		const uint nextWindow = 2;
		for (int i = 0; i < limit; i++)
		{
			window = Win32NativeApi.GetWindow(window, nextWindow);
			if (window == 0)
				return false;
			if (window == candidate)
				return true;
		}
		return false;
	}

	internal static bool IsWindowHitTestable(nint hWnd) =>
		Win32NativeApi.GetWindowRect(hWnd, out var bounds) && IsWindowHitTestable(hWnd, bounds);

	private static bool IsWindowHitTestable(nint hWnd, NativeRect bounds)
	{
		Span<nint> samples = stackalloc nint[_anchorFractions.Length];
		int sampleCount = 0;
		for (int i = 0; i < samples.Length; i++)
		{
			var (x, y) = _anchorFractions[i];
			var point = new PixelPoint
			{
				X = bounds.Left + (int)((bounds.Right - bounds.Left) * x),
				Y = bounds.Top + (int)((bounds.Bottom - bounds.Top) * y)
			};
			nint candidate = Win32NativeApi.GetAncestor(Win32NativeApi.WindowFromPoint(point), 2u);
			if (candidate == hWnd || candidate == 0)
				return false;
			samples[sampleCount++] = candidate;
		}
		const uint nextWindow = 2;
		nint current = hWnd;
		for (int step = 0; step < 64; step++)
		{
			current = Win32NativeApi.GetWindow(current, nextWindow);
			if (current == 0)
				return true;
			for (int index = 0; index < sampleCount; index++)
			{
				if (samples[index] == current)
					return false;
			}
		}
		return true;
	}
}
