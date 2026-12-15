using System;
using System.Collections.Generic;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

	internal sealed class TrayPopupWatcher
{
	private readonly int _processId;
	private readonly Func<int, HashSet<nint>> _readVisibleWindows;
	private readonly HashSet<nint> _baseline;

	public bool HasPopup { get; private set; }

	internal Func<bool> CreateKeepOpenGuard() => Poll;

	public TrayPopupWatcher(int processId, Func<int, HashSet<nint>>? readVisibleWindows = null)
	{
		_processId = processId;
		_readVisibleWindows = readVisibleWindows ?? ReadProcessVisibleWindows;
		_baseline = processId > 0 ? _readVisibleWindows(processId) : new HashSet<nint>();
	}

	public bool Poll()
	{
		if (_processId <= 0)
		{
			return false;
		}
		HashSet<nint> visible = _readVisibleWindows(_processId);
		bool popup = false;
		foreach (nint window in visible)
		{
			if (!_baseline.Contains(window))
			{
				popup = true;
				break;
			}
		}
		HasPopup = popup;
		return popup;
	}

	private static HashSet<nint> ReadProcessVisibleWindows(int processId)
	{
		var visible = new HashSet<nint>();
		uint expected = (uint)processId;
		Win32NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (Win32NativeApi.GetWindowThreadProcessId(window, out uint owner) != 0 && owner == expected
				&& Win32NativeApi.IsWindowVisible(window)
				&& Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
				&& bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
			{
				visible.Add(window);
			}
			return true;
		}, 0);
		return visible;
	}
}
