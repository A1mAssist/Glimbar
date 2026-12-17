using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct TrayPopupWindowInfo(
	nint Handle,
	string ClassName,
	long Style,
	long ExtendedStyle,
	nint Owner,
	NativeRect Bounds)
{
	public bool HasSameShape(TrayPopupWindowInfo other) =>
		string.Equals(ClassName, other.ClassName, StringComparison.Ordinal)
		&& Style == other.Style && ExtendedStyle == other.ExtendedStyle && Owner == other.Owner
		&& Bounds.Left == other.Bounds.Left && Bounds.Top == other.Bounds.Top
		&& Bounds.Right == other.Bounds.Right && Bounds.Bottom == other.Bounds.Bottom;
}

internal sealed class TrayPopupWatcher
{
	private const long PopupStyle = 0x80000000L;
	private const long TopmostStyle = 0x8L;
	private const long ToolWindowStyle = 0x80L;
	private const long NoActivateStyle = 0x08000000L;

	private readonly int _processId;
	private readonly Func<int, HashSet<nint>>? _readVisibleHandles;
	private readonly Func<int, IReadOnlyList<TrayPopupWindowInfo>>? _readVisibleWindows;
	private readonly HashSet<nint> _baselineHandles = new();
	private readonly Dictionary<nint, TrayPopupWindowInfo> _baselineWindows = new();

	public bool HasPopup { get; private set; }

	internal Func<bool> CreateKeepOpenGuard() => Poll;

	public TrayPopupWatcher(int processId, Func<int, HashSet<nint>>? readVisibleWindows = null)
	{
		_processId = processId;
		if (readVisibleWindows != null)
		{
			_readVisibleHandles = readVisibleWindows;
			if (processId > 0)
			{
				_baselineHandles = new HashSet<nint>(readVisibleWindows(processId));
			}
			return;
		}
		_readVisibleWindows = ReadVisibleWindows;
		CaptureBaseline();
	}

	internal TrayPopupWatcher(int processId, Func<int, IReadOnlyList<TrayPopupWindowInfo>> readVisibleWindows)
	{
		_processId = processId;
		_readVisibleWindows = readVisibleWindows;
		CaptureBaseline();
	}

	private void CaptureBaseline()
	{
		if (_processId > 0)
		{
			foreach (TrayPopupWindowInfo window in _readVisibleWindows!(_processId))
			{
				_baselineWindows[window.Handle] = window;
			}
		}
	}

	public bool Poll()
	{
		if (_processId <= 0)
		{
			return false;
		}
		if (_readVisibleHandles != null)
		{
			HashSet<nint> visible = _readVisibleHandles(_processId);
			bool popup = visible.Any(window => !_baselineHandles.Contains(window));
			HasPopup = popup;
			return popup;
		}
		bool found = false;
		foreach (TrayPopupWindowInfo window in _readVisibleWindows!(_processId))
		{
			if (!IsAppPopupWindow(window))
			{
				continue;
			}
			if (_baselineWindows.TryGetValue(window.Handle, out TrayPopupWindowInfo previous)
				&& previous.HasSameShape(window) && !IsTransientPopupClass(window.ClassName))
			{
				// A permanent popup-style window (for example a pinned mini player)
				// was already visible when hover began and is not our app tooltip.
				continue;
			}
			found = true;
			break;
		}
		HasPopup = found;
		return found;
	}

	private static bool IsAppPopupWindow(TrayPopupWindowInfo window)
	{
		if (window.ClassName is "Electron_NotifyIconHostWindow" or "Chrome_WidgetWin_0"
			or "MSCTFIME UI" or "IME")
		{
			return false;
		}
		if (IsTransientPopupClass(window.ClassName))
		{
			return true;
		}
		if ((window.Style & PopupStyle) != 0)
		{
			return true;
		}
		bool chrome = window.ClassName.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
		bool toolLike = (window.ExtendedStyle & (TopmostStyle | ToolWindowStyle | NoActivateStyle)) != 0;
		return toolLike && (window.Owner != 0 || chrome);
	}

	private static bool IsTransientPopupClass(string className) =>
		className is "#32768" or "tooltips_class32";

	private static IReadOnlyList<TrayPopupWindowInfo> ReadVisibleWindows(int processId)
	{
		var visible = new List<TrayPopupWindowInfo>();
		uint expected = (uint)processId;
		Win32NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (Win32NativeApi.GetWindowThreadProcessId(window, out uint owner) != 0 && owner == expected
				&& Win32NativeApi.IsWindowVisible(window)
				&& Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
				&& bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
			{
				visible.Add(new TrayPopupWindowInfo(
					window,
					ReadClassName(window),
					(long)Win32NativeApi.GetWindowLongPtr(window, -16),
					(long)Win32NativeApi.GetWindowLongPtr(window, -20),
					Win32NativeApi.GetWindow(window, 4u),
					bounds));
			}
			return true;
		}, 0);
		return visible;
	}

	private static string ReadClassName(nint window)
	{
		char[] buffer = new char[128];
		int length = Win32NativeApi.GetClassName(window, buffer, buffer.Length);
		return length > 0 ? new string(buffer, 0, length) : string.Empty;
	}
}
