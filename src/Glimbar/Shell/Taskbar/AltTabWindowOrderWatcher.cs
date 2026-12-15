using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed class AltTabWindowOrderWatcher : IDisposable
{
	private const uint _rootOwnerFlag = 3u;

	private static readonly bool _traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1";

	private readonly WindowHandleRecency _recency = new WindowHandleRecency();

	private readonly Win32NativeApi.WinEventProc _winEventCallback;

	private readonly nint _winEventHook;

	private nint _lastForegroundWindow;

	public AltTabWindowOrderWatcher()
	{
		_winEventCallback = (nint hookHandle, uint eventType, nint windowHandle, int objectId, int childId, uint eventThreadId, uint eventTime) =>
		{
			if (objectId == 0)
			{
				RememberForeground(windowHandle);
			}
		};
		_winEventHook = Win32NativeApi.SetWinEventHook(3u, 3u, 0, _winEventCallback, 0u, 0u, 0u);
		if (_winEventHook == 0)
		{
			AppLogger.Log("Alt+Tab ring: window changes cannot be watched; the windows come in the order they lie in");
		}
		RememberForeground(Win32NativeApi.GetForegroundWindow());
	}

	public void PollForegroundWindow()
	{
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		if (foregroundWindow != _lastForegroundWindow)
		{
			RememberForeground(foregroundWindow);
		}
	}

	public (IReadOnlyList<nint> Order, bool FirstIsInFront) OrderByRecency(IReadOnlyList<nint> handles)
	{
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		RememberForeground(foregroundWindow);
		IReadOnlyList<nint> orderedHandles = _recency.OrderByRecency(handles);
		if (_traceEnabled)
		{
			AppLogger.Log("Alt+Tab ring: the windows in order " + string.Join(" ", orderedHandles.Select((nint value) =>
			{
				return $"0x{value:X}";
			})));
		}
		return (Order: orderedHandles, FirstIsInFront: orderedHandles.Count > 0 && (orderedHandles[0] == foregroundWindow || orderedHandles[0] == Win32NativeApi.GetAncestor(foregroundWindow, 3u)));
	}

	private void RememberForeground(nint hwnd)
	{
		if (hwnd != 0)
		{
			_lastForegroundWindow = hwnd;
			_recency.Remember(Win32NativeApi.GetAncestor(hwnd, 3u));
			_recency.Remember(hwnd);
			if (_traceEnabled)
			{
				AppLogger.Log($"Alt+Tab ring: in front 0x{hwnd:X}");
			}
		}
	}

	public void Dispose()
	{
		if (_winEventHook != 0)
		{
			Win32NativeApi.UnhookWinEvent(_winEventHook);
		}
	}
}
