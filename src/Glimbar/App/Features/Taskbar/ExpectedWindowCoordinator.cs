using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App.Features.Taskbar;

internal sealed class ExpectedWindowCoordinator
{
	private readonly Func<IReadOnlyList<TaskWindow>> _getShellWindows;
	private readonly Func<int> _getSecondaryOverlayCount;
	private readonly Func<TaskWindow, string> _resolveProcessName;
	private readonly Func<double> _nowSeconds;
	private readonly List<ExpectedWindow> _expectedWindows = new List<ExpectedWindow>();

	private sealed record ExpectedWindow(string AppKey, nint Monitor, HashSet<nint> Known, double Until);

	internal ExpectedWindowCoordinator(
		Func<IReadOnlyList<TaskWindow>> getShellWindows,
		Func<int> getSecondaryOverlayCount,
		Func<TaskWindow, string> resolveProcessName,
		Func<double> nowSeconds)
	{
		_getShellWindows = getShellWindows;
		_getSecondaryOverlayCount = getSecondaryOverlayCount;
		_resolveProcessName = resolveProcessName;
		_nowSeconds = nowSeconds;
	}

	internal void Track(string processName, nint shellWindowHandle)
	{
		if (shellWindowHandle == 0 || _getSecondaryOverlayCount() == 0)
			return;

		var known = _getShellWindows()
			.Where(window => _resolveProcessName(window) == processName)
			.Select(window => window.Handle).ToHashSet();
		_expectedWindows.Add(new ExpectedWindow(processName, shellWindowHandle, known, _nowSeconds() + 10));
	}

	internal void Reconcile(double nowSeconds)
	{
		if (_expectedWindows.Count == 0)
			return;

		var windows = _getShellWindows();
		for (int index = _expectedWindows.Count - 1; index >= 0; index--)
		{
			var expected = _expectedWindows[index];
			var opened = windows.FirstOrDefault(window => _resolveProcessName(window) == expected.AppKey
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
