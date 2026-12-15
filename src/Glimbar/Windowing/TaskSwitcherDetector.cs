using System;
using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

internal static class TaskSwitcherDetector
{
	private const double MinimumMonitorCoverage = 0.75;
	private const string ClassicSwitcher = "TaskSwitcherWnd";
	private static readonly string[] SwitcherClasses =
	[
		"XamlExplorerHostIslandWindow",
		"MultitaskingViewFrame",
		ClassicSwitcher
	];

	public static bool IsTaskSwitcherOpen()
	{
		foreach (string className in SwitcherClasses)
		{
			nint window = 0;
			while ((window = Win32NativeApi.FindWindowEx(0, window, className, null)) != 0)
			{
				if (Win32NativeApi.IsWindowVisible(window) && !IsCloaked(window) &&
					(className == ClassicSwitcher || CoversMostOfMonitor(window)))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static bool CoversMostOfMonitor(nint window)
	{
		if (!Win32NativeApi.GetWindowRect(window, out NativeRect bounds))
		{
			return false;
		}
		var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		nint handle = Win32NativeApi.MonitorFromWindow(window, Win32NativeApi.MonitorDefaultToNearest);
		return Win32NativeApi.GetMonitorInfo(handle, ref monitor) && CoversMostOfMonitor(bounds, monitor.Bounds);
	}

	internal static bool CoversMostOfMonitor(NativeRect window, NativeRect monitor)
	{
		int overlapWidth = Math.Min(window.Right, monitor.Right) - Math.Max(window.Left, monitor.Left);
		int overlapHeight = Math.Min(window.Bottom, monitor.Bottom) - Math.Max(window.Top, monitor.Top);
		return overlapWidth >= monitor.Width * MinimumMonitorCoverage &&
			overlapHeight >= monitor.Height * MinimumMonitorCoverage;
	}

	private static bool IsCloaked(nint window)
	{
		const uint DwmCloaked = 14;
		return Win32NativeApi.DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
	}
}
