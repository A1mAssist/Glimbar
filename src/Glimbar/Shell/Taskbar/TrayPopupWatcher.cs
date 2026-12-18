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
	private readonly char[] _classNameBuffer = new char[128];
	private readonly Win32NativeApi.EnumWindowsProc _enumWindowsCallback;
	private uint _scanExpectedProcessId;
	private bool _scanForBaseline;
	private bool _pollFound;

	public bool HasPopup { get; private set; }

	internal Func<bool> CreateKeepOpenGuard() => Poll;

	public TrayPopupWatcher(int processId, Func<int, HashSet<nint>>? readVisibleWindows = null)
	{
		_processId = processId;
		_enumWindowsCallback = OnEnumWindow;
		if (readVisibleWindows != null)
		{
			_readVisibleHandles = readVisibleWindows;
			if (processId > 0)
			{
				_baselineHandles = new HashSet<nint>(readVisibleWindows(processId));
			}
			return;
		}
		CaptureBaseline();
	}

	internal TrayPopupWatcher(int processId, Func<int, IReadOnlyList<TrayPopupWindowInfo>> readVisibleWindows)
	{
		_processId = processId;
		_enumWindowsCallback = OnEnumWindow;
		_readVisibleWindows = readVisibleWindows;
		CaptureBaseline();
	}

	private void CaptureBaseline()
	{
		if (_processId <= 0)
		{
			return;
		}
		if (_readVisibleWindows != null)
		{
			foreach (TrayPopupWindowInfo window in _readVisibleWindows(_processId))
			{
				_baselineWindows[window.Handle] = window;
			}
			return;
		}
		_scanExpectedProcessId = (uint)_processId;
		_scanForBaseline = true;
		Win32NativeApi.EnumWindows(_enumWindowsCallback, 0);
		_scanForBaseline = false;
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
		if (_readVisibleWindows == null)
		{
			return PollNative();
		}
		bool found = false;
		foreach (TrayPopupWindowInfo window in _readVisibleWindows(_processId))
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

	private bool PollNative()
	{
		_pollFound = false;
		_scanExpectedProcessId = (uint)_processId;
		_scanForBaseline = false;
		Win32NativeApi.EnumWindows(_enumWindowsCallback, 0);
		HasPopup = _pollFound;
		return _pollFound;
	}

	private bool OnEnumWindow(nint window, nint _)
	{
		if (!TryReadVisibleWindow(window, _scanExpectedProcessId, out TrayPopupWindowInfo info, allocateClass: _scanForBaseline))
		{
			return true;
		}
		if (_scanForBaseline)
		{
			_baselineWindows[info.Handle] = info;
			return true;
		}
		ReadOnlySpan<char> className = ReadClassName(window);
		if (!IsAppPopupWindow(className, info.Style, info.ExtendedStyle, info.Owner))
		{
			return true;
		}
		if (_baselineWindows.TryGetValue(info.Handle, out TrayPopupWindowInfo previous)
			&& HasSameShape(previous, className, info.Style, info.ExtendedStyle, info.Owner, info.Bounds)
			&& !IsTransientPopupClass(className))
		{
			return true;
		}
		_pollFound = true;
		return false;
	}

	private static bool IsAppPopupWindow(TrayPopupWindowInfo window) =>
		IsAppPopupWindow(window.ClassName, window.Style, window.ExtendedStyle, window.Owner);

	private static bool IsAppPopupWindow(ReadOnlySpan<char> className, long style, long extendedStyle, nint owner)
	{
		if (className.SequenceEqual("Electron_NotifyIconHostWindow")
			|| className.SequenceEqual("Chrome_WidgetWin_0")
			|| className.SequenceEqual("MSCTFIME UI")
			|| className.SequenceEqual("IME"))
		{
			return false;
		}
		if (IsTransientPopupClass(className))
		{
			return true;
		}
		if ((style & PopupStyle) != 0)
		{
			return true;
		}
		bool chrome = className.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
		bool toolLike = (extendedStyle & (TopmostStyle | ToolWindowStyle | NoActivateStyle)) != 0;
		return toolLike && (owner != 0 || chrome);
	}

	private static bool IsTransientPopupClass(ReadOnlySpan<char> className) =>
		className.SequenceEqual("#32768") || className.SequenceEqual("tooltips_class32");

	private static bool HasSameShape(TrayPopupWindowInfo previous, ReadOnlySpan<char> className, long style,
		long extendedStyle, nint owner, NativeRect bounds) =>
		className.SequenceEqual(previous.ClassName)
		&& style == previous.Style && extendedStyle == previous.ExtendedStyle && owner == previous.Owner
		&& bounds.Left == previous.Bounds.Left && bounds.Top == previous.Bounds.Top
		&& bounds.Right == previous.Bounds.Right && bounds.Bottom == previous.Bounds.Bottom;

	private bool TryReadVisibleWindow(nint window, uint expected, out TrayPopupWindowInfo info, bool allocateClass = true)
	{
		info = default;
		if (Win32NativeApi.GetWindowThreadProcessId(window, out uint processId) == 0
			|| processId != expected
			|| !Win32NativeApi.IsWindowVisible(window)
			|| !Win32NativeApi.GetWindowRect(window, out NativeRect bounds)
			|| bounds.Right <= bounds.Left
			|| bounds.Bottom <= bounds.Top)
		{
			return false;
		}
		info = new TrayPopupWindowInfo(
			window,
			allocateClass ? ReadClassName(window).ToString() : "",
			(long)Win32NativeApi.GetWindowLongPtr(window, -16),
			(long)Win32NativeApi.GetWindowLongPtr(window, -20),
			Win32NativeApi.GetWindow(window, 4u),
			bounds);
		return true;
	}

	private ReadOnlySpan<char> ReadClassName(nint window)
	{
		int length = Win32NativeApi.GetClassName(window, _classNameBuffer, _classNameBuffer.Length);
		return length > 0 ? _classNameBuffer.AsSpan(0, Math.Min(length, _classNameBuffer.Length)) : ReadOnlySpan<char>.Empty;
	}
}
