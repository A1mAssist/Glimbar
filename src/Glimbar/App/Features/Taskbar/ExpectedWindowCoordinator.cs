using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App.Features.Taskbar;

internal sealed class ExpectedWindowCoordinator
{
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly TaskbarMenuCoordinator _taskbarMenu;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly List<ExpectedWindow> _expectedWindows = new List<ExpectedWindow>();

	private sealed record ExpectedWindow(string AppKey, nint Monitor, HashSet<nint> Known, double Until);

	internal ExpectedWindowCoordinator(
		TaskbarOverlayCoordinator taskbarOverlays,
		TaskbarMenuCoordinator taskbarMenu,
		Stopwatch uptimeStopwatch)
	{
		_taskbarOverlays = taskbarOverlays;
		_taskbarMenu = taskbarMenu;
		_uptimeStopwatch = uptimeStopwatch;
	}

	internal void Track(string processName, nint shellWindowHandle)
	{
		if (shellWindowHandle == 0 || _taskbarOverlays.SecondaryOverlays.Count == 0)
			return;

		var known = (_taskbarOverlays.ShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>())
			.Where(window => _taskbarMenu.ResolveWindowProcessName(window) == processName)
			.Select(window => window.Handle).ToHashSet();
		_expectedWindows.Add(new ExpectedWindow(processName, shellWindowHandle, known, _uptimeStopwatch.Elapsed.TotalSeconds + 10));
	}

	internal void Reconcile(double nowSeconds)
	{
		if (_expectedWindows.Count == 0)
			return;

		var windows = _taskbarOverlays.ShellHost?.ShellState.Windows ?? Array.Empty<TaskWindow>();
		for (int index = _expectedWindows.Count - 1; index >= 0; index--)
		{
			var expected = _expectedWindows[index];
			var opened = windows.FirstOrDefault(window => _taskbarMenu.ResolveWindowProcessName(window) == expected.AppKey
				&& !expected.Known.Contains(window.Handle));
			if (opened != null && AltTabWindowOrderQuery.EnsureWindowOnMonitor(opened.Handle, expected.Monitor))
			{
				AppLogger.Log($"Taskbar: {expected.AppKey} opened on another screen; moved to the screen it was started from");
			}
			if (opened != null || nowSeconds >= expected.Until)
				_expectedWindows.RemoveAt(index);
		}
	}
}
