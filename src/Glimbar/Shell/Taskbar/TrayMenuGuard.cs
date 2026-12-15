using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct TrayWindowInfo(
	nint Handle,
	uint ProcessId,
	string ClassName,
	long Style,
	long ExtendedStyle,
	bool HasOwner);

internal sealed record TrayDesktopSnapshot(
	nint ForegroundWindow,
	uint ForegroundProcessId,
	bool ForegroundVisible,
	IReadOnlyList<TrayWindowInfo> VisibleWindows);

// A tray program answers a right click with any of several popup styles: a system
// #32768 menu, a WinForms/Qt/Electron topmost popup, or a menu owned by a helper process.
// Windows grants the tray program foreground rights and lets that popup keep focus, so
// the panel that launched the click must stay out of the way until the popup is gone.
internal sealed class TrayMenuGuard
{
	private const long PopupStyle = 0x80000000L;
	private const long TopmostStyle = 0x8L;
	private const long OwnerTakeoverGraceMs = 500L;

	private readonly object _gate = new();
	private readonly Func<TrayDesktopSnapshot> _readSnapshot;
	private readonly Func<long> _nowMs;
	private readonly uint _ownProcessId;
	private int _processId;
	private long _armedAtMs;
	private HashSet<nint> _baseline = new();
	private Dictionary<nint, uint> _popupWindows = new();

	public bool HasPopup { get; private set; }

	internal TrayMenuGuard(Func<TrayDesktopSnapshot>? readSnapshot = null, Func<long>? nowMs = null, uint ownProcessId = 0)
	{
		_readSnapshot = readSnapshot ?? ReadDesktopSnapshot;
		_nowMs = nowMs ?? (static () => Environment.TickCount64);
		_ownProcessId = ownProcessId != 0 ? ownProcessId : (uint)Environment.ProcessId;
	}

	public void Arm(int processId)
	{
		if (processId <= 0)
		{
			Reset();
			return;
		}
		TrayDesktopSnapshot snapshot = _readSnapshot();
		lock (_gate)
		{
			_processId = processId;
			_armedAtMs = _nowMs();
			_baseline = new HashSet<nint>(snapshot.VisibleWindows
				.Where(static window => window.Handle != 0)
				.Select(static window => window.Handle));
			_popupWindows = new Dictionary<nint, uint>();
			HasPopup = false;
		}
	}

	public void Reset()
	{
		lock (_gate)
		{
			_processId = 0;
			_armedAtMs = 0L;
			_baseline.Clear();
			_popupWindows.Clear();
			HasPopup = false;
		}
	}

	public bool Poll()
	{
		lock (_gate)
		{
			if (_processId <= 0)
			{
				HasPopup = false;
				return false;
			}
			TrayDesktopSnapshot snapshot = _readSnapshot();
			long now = _nowMs();
			var visible = new HashSet<nint>(snapshot.VisibleWindows
				.Where(static window => window.Handle != 0)
				.Select(static window => window.Handle));
			foreach (nint handle in _popupWindows.Keys.ToArray())
			{
				if (!visible.Contains(handle))
				{
					_popupWindows.Remove(handle);
				}
			}
			foreach (TrayWindowInfo window in snapshot.VisibleWindows)
			{
				if (window.Handle == 0 || window.ProcessId == _ownProcessId || _baseline.Contains(window.Handle))
				{
					continue;
				}
				bool fromOwner = window.ProcessId == (uint)_processId;
				bool fromForegroundProcess = snapshot.ForegroundProcessId != 0
					&& snapshot.ForegroundProcessId != _ownProcessId
					&& window.ProcessId == snapshot.ForegroundProcessId;
				// A helper/broker process answers the click promptly. Restricting it to that
				// short window stops unrelated later popups (Start, toasts) from latching.
				bool helperResponse = now - _armedAtMs <= OwnerTakeoverGraceMs && fromForegroundProcess
					&& (IsPopupWindow(window) || !snapshot.ForegroundVisible || window.HasOwner);
				if (fromOwner || helperResponse)
				{
					_popupWindows[window.Handle] = window.ProcessId;
				}
			}
			bool popup = IsPopupHoldingForeground(snapshot, now);
			HasPopup = popup;
			return popup;
		}
	}

	private bool IsPopupHoldingForeground(TrayDesktopSnapshot snapshot, long now)
	{
		nint foreground = snapshot.ForegroundWindow;
		uint foregroundPid = snapshot.ForegroundProcessId;
		if (foreground == 0 || foregroundPid == 0 || foregroundPid == _ownProcessId)
		{
			return false;
		}
		if (foregroundPid == (uint)_processId)
		{
			// The popup or its hidden owner window holds the foreground.
			if (_popupWindows.Count > 0 || !snapshot.ForegroundVisible)
			{
				return true;
			}
			// Some frameworks bring an existing window forward just before creating
			// the menu. Give that window a brief chance to turn into a popup.
			return now - _armedAtMs <= OwnerTakeoverGraceMs;
		}
		if (_popupWindows.TryGetValue(foreground, out uint foregroundWindowOwner) && foregroundWindowOwner == foregroundPid)
		{
			return true;
		}
		// Helper processes sometimes hold the foreground with a hidden owner window
		// while their visible menu window stays on screen.
		foreach (uint popupProcessId in _popupWindows.Values)
		{
			if (popupProcessId == foregroundPid)
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsPopupWindow(TrayWindowInfo window)
	{
		if (window.ClassName == "#32768")
		{
			return true;
		}
		if (window.ClassName == "tooltips_class32")
		{
			return false;
		}
		return (window.Style & PopupStyle) != 0
			&& (window.ExtendedStyle & TopmostStyle) != 0;
	}

	private static TrayDesktopSnapshot ReadDesktopSnapshot()
	{
		nint foreground = Win32NativeApi.GetForegroundWindow();
		uint foregroundPid = 0;
		if (foreground != 0)
		{
			Win32NativeApi.GetWindowThreadProcessId(foreground, out foregroundPid);
		}
		bool foregroundVisible = foreground != 0 && Win32NativeApi.IsWindowVisible(foreground);
		List<TrayWindowInfo> windows = new List<TrayWindowInfo>();
		Win32NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (Win32NativeApi.GetWindowThreadProcessId(window, out uint processId) == 0 || processId == 0
				|| !Win32NativeApi.IsWindowVisible(window))
			{
				return true;
			}
			if (!Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
				|| bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
			{
				return true;
			}
			windows.Add(new TrayWindowInfo(
				window,
				processId,
				ReadClassName(window),
				(long)Win32NativeApi.GetWindowLongPtr(window, -16),
				(long)Win32NativeApi.GetWindowLongPtr(window, -20),
				Win32NativeApi.GetWindow(window, 4u) != 0));
			return true;
		}, 0);
		return new TrayDesktopSnapshot(foreground, foregroundPid, foregroundVisible, windows);
	}

	private static string ReadClassName(nint window)
	{
		char[] buffer = new char[128];
		int length = Win32NativeApi.GetClassName(window, buffer, buffer.Length);
		return length > 0 ? new string(buffer, 0, length) : string.Empty;
	}
}
