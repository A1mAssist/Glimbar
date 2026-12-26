using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private bool _fullscreen;
	private bool _hidden;
	private bool _tourHidden;
	private BarReveal _reveal;
	private bool _waitingForFirstFrame;
	private float _firstFrameWaitSeconds;
	private const float RevealPaddingDip = 12f;
	private bool _autoHide;
	private bool _hasMaximizedWindow;
	private double _lastKeepVisibleAt;
	private double _lastMaximizedAt;
	private const float AutoHideMarginDip = 80f;
	private const int RevealEdgePixels = 2;
	private bool _lastLoggedFullscreen;
	private double _lastVisibilityLogAt;
	private int _suppressedVisibilityLogs;
	private const long ProcessNameCacheMilliseconds = 2000L;
	private readonly Dictionary<uint, (long ExpiresAt, string Name)> _processNames = new();
	private nint _lastVisibilityWindow;
	private bool _lastWindowHidesBar;
	private bool _wasMaximizedOrSnapped;
	private const uint RootOwner = 3u;
	private const ulong CaptionStyle = 0xC00000;
	private const uint ExtendedFrameBounds = 9u;

	private static readonly HashSet<string> ShellOverlayProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"StartMenuExperienceHost",
		"SearchHost",
		"SearchUI",
		"SearchApp",
		"ShellExperienceHost",
		"TextInputHost"
	};

	private const ulong ThickFrameStyle = 0x40000;
	private const uint InMoveSize = 2u;
	private static readonly IsWindowArrangedProc? IsWindowArranged = ((NativeLibrary.TryLoad("user32.dll", out var handle) && NativeLibrary.TryGetExport(handle, "IsWindowArranged", out var address)) ? Marshal.GetDelegateForFunctionPointer<IsWindowArrangedProc>(address) : null);
	private nint _cachedTopWindow;
	private uint _cachedTopWindowProcessId;
	private uint _cachedTopWindowThreadId;
	private string _cachedTopWindowProcess = "";
	private double _lastWindowScanAt;
	private const double WindowScanIntervalSeconds = 0.25;
	private nint _visibilityProbeWindow;
	private readonly char[] _windowClassBuffer = new char[64];
	private bool _visibilityProbeIgnoredClass;
	private bool _visibilityProbeShellClass;
	private bool _visibilityProbeOwnOverlayClass;
	private string _visibilityProbeProcess = "";
	private Win32NativeApi.EnumWindowsProc? _findTopWindowCallback;
	private Win32NativeApi.EnumWindowsProc? _findMaximizedSiblingCallback;
	private nint _scanDesktopWindow;
	private nint _scanTopWindow;
	private uint _scanSiblingProcessId;
	private nint _scanSiblingWindow;
	private bool _scanFoundSibling;

	public bool IsHidden()
	{
		return _hidden;
	}

	public bool IsFullscreen()
	{
		return Volatile.Read(in _fullscreen);
	}

	public void SetFullscreen(bool fullscreen)
	{
		if (_fullscreen != fullscreen)
		{
			_fullscreen = fullscreen;
			UpdateVisibility();
		}
	}

	public void SetTourHidden(bool hidden)
	{
		if (_tourHidden != hidden)
		{
			_tourHidden = hidden;
			UpdateVisibility();
		}
	}

	public void SetAutoHide(bool autoHide)
	{
		if (_autoHide != autoHide)
		{
			_autoHide = autoHide;
			_hasMaximizedWindow = false;
			_lastMaximizedAt = double.MinValue;
			AppLogger.Log(autoHide ? "Taskbar: hides over maximized windows; no strip kept" : "Taskbar: keeps its strip along the bottom again");
			RefreshAppBar();
			UpdateVisibility();
		}
	}

	private void LogAutoHideChange(bool hiding)
	{
		if (_nowSeconds - _lastVisibilityLogAt < 2.0)
		{
			_suppressedVisibilityLogs++;
			return;
		}
		string suppressed = _suppressedVisibilityLogs > 0
			? $" ({_suppressedVisibilityLogs} more switch(es) in the last seconds)"
			: "";
		_lastVisibilityLogAt = _nowSeconds;
		_suppressedVisibilityLogs = 0;
		AppLogger.Log((hiding ? "Taskbar: hides over a maximized window" : "Taskbar: shows again") + suppressed + (hiding ? (" (" + TaskbarActivator.GetProcessName(_lastVisibilityWindow) + ")") : ""));
	}

	private void UpdateVisibility()
	{
		if (_fullscreen != _lastLoggedFullscreen)
		{
			_lastLoggedFullscreen = _fullscreen;
			AppLogger.Log(_fullscreen ? "Taskbar: a game or a fullscreen app is in front; the bar steps aside" : "Taskbar: back");
		}
		bool hide = _fullscreen || _tourHidden || VisibilityPolicy.ShouldDelayHide(_autoHide, _nowSeconds - _lastMaximizedAt, _nowSeconds - _lastKeepVisibleAt);
		if (hide == _hidden)
		{
			return;
		}
		_hidden = hide;
		if (!_fullscreen)
		{
			LogAutoHideChange(hide);
		}
		bool animate = !ReduceMotion && !_fullscreen && !_tourHidden;
		if (hide)
		{
			ResetDockSwell();
			if (_trayDrag != null || _pinDrag != null) CancelPointerGesture();
			else ClearPointerState();
			_reveal = _reveal.StartHiding(animate && !_waitingForFirstFrame);
			if (_reveal.Gone)
			{
				HideWindow();
			}
			else
			{
				_overlayWindow.SetClickThrough(true);
			}
		}
		else
		{
			ResetDockSwell();
			bool wasGone = _reveal.Gone;
			_reveal = _reveal.StartShowing(animate);
			if (wasGone)
			{
				_waitingForFirstFrame = true;
				_firstFrameWaitSeconds = 0f;
			}
			if (_backdropCapture != null)
			{
				_backdropCapture.SetPaused(false);
			}
		}
		NeedsRedraw = true;
	}

	private void HideWindow()
	{
		_waitingForFirstFrame = false;
    _taskbarRenderer.SnapTrayChevron(false);
		_overlayWindow.SetVisible(false);
		_glassUnderlay?.Hide();
		_taskbarRenderer.ResetBackdrop();
		if (_backdropCapture != null)
		{
			_backdropCapture.SetPaused(true);
		}
	}

	private void ShowWindow()
	{
		_waitingForFirstFrame = false;
		_overlayWindow.SetVisible(true);
		UpdateGlassUnderlayShape();
	}

	private int GetRevealTravelPixels()
	{
		return TaskbarRevealGeometry.GetTravelPixels(IsVertical() ? GetWindowWidthPixels() : GetWindowHeightPixels(),
			_stripThicknessPixels, RenderScale, RevealPaddingDip);
	}

	private void UpdateAutoHide(PixelPoint cursor, double now, nint foreground)
	{
		if (foreground != _visibilityProbeWindow)
		{
			_visibilityProbeWindow = foreground;
			ReadOnlySpan<char> windowClass = foreground != 0 ? ReadWindowClassName(foreground) : ReadOnlySpan<char>.Empty;
			_visibilityProbeIgnoredClass = IsIgnoredWindowClass(windowClass);
			_visibilityProbeShellClass = IsDesktopOrTaskbarClass(windowClass);
			_visibilityProbeOwnOverlayClass = IsOwnOverlayClass(windowClass);
			_visibilityProbeProcess = foreground != 0 ? TaskbarActivator.GetProcessName(foreground) : "";
		}
		bool shellUiForeground = _visibilityProbeProcess.Length > 0 && ShellOverlayProcesses.Contains(_visibilityProbeProcess);
		bool shellForeground = shellUiForeground || _visibilityProbeShellClass;
		bool ownOverlayForeground = _visibilityProbeOwnOverlayClass && IsOwnOverlayForeground(foreground);
		nint candidate = 0;
		uint candidateThreadId = 0;
		if (shellUiForeground)
		{
			_hasMaximizedWindow = false;
			_wasMaximizedOrSnapped = false;
		}
		else if (!ownOverlayForeground && IsAutoHideCandidate(foreground, out _, out _, out candidateThreadId, _visibilityProbeProcess, allowOwnWindow: true, knownIgnoredClass: _visibilityProbeIgnoredClass))
		{
			candidate = foreground;
		}
		else if (!TopmostWindowPlacement.IsShowDesktopActive)
		{
			candidate = FindTopWindowOnMonitor(now, out candidateThreadId);
		}
		if (!shellUiForeground)
		{
			_hasMaximizedWindow = candidate != 0 && ShouldHideForWindow(candidate, candidateThreadId);
		}
		if (_hasMaximizedWindow)
		{
			_lastMaximizedAt = now;
		}
		bool showOverShell = VisibilityPolicy.ShouldShowOverShell(candidate != 0, shellForeground, IsMenuOrFlyoutOpen);
		SKRect bounds = GetBarBounds();
		float margin = AutoHideMarginDip * RenderScale;
		var (x, y) = ScreenToBarPixels(cursor.X, cursor.Y);
		bool withinWidth = x >= bounds.Left * RenderScale - margin && x <= bounds.Right * RenderScale + margin;
		int depth = _overlayDepthPixels;
		bool atEdge = withinWidth && y >= (float)(depth - RevealEdgePixels) && y < (float)depth;
		bool nearStrip = withinWidth && y >= (float)(depth - _stripThicknessPixels) - margin / 4f && y < (float)depth;
		if (VisibilityPolicy.ShouldKeepShowing(!_hidden, atEdge, nearStrip) || HasPointerInteraction() || IsMenuOrFlyoutOpen || showOverShell)
		{
			_lastKeepVisibleAt = now;
		}
		UpdateVisibility();
	}

	private bool IsAutoHideCandidate(nint window, string? knownProcess = null, bool allowOwnWindow = false, bool? knownIgnoredClass = null)
	{
		return IsAutoHideCandidate(window, out _, out _, out _, knownProcess, allowOwnWindow, knownIgnoredClass);
	}

	private bool IsAutoHideCandidate(nint window, out string processName, out uint processId, out uint threadId, string? knownProcess = null, bool allowOwnWindow = false, bool? knownIgnoredClass = null, uint? knownProcessId = null, uint? knownThreadId = null)
	{
		processName = string.Empty;
		processId = 0;
		threadId = 0;
		if (window == 0 || !Win32NativeApi.IsWindowVisible(window) || Win32NativeApi.IsIconic(window) || !IsOnCurrentMonitor(window))
		{
			return false;
		}
		if (knownThreadId.HasValue)
		{
			threadId = knownThreadId.Value;
			processId = knownProcessId ?? 0;
		}
		else
		{
			threadId = (uint)Win32NativeApi.GetWindowThreadProcessId(window, out uint queriedProcessId);
			processId = knownProcessId ?? (threadId != 0 ? queriedProcessId : 0);
		}
		if (processId == 0 || (processId == (uint)Environment.ProcessId && !allowOwnWindow))
		{
			return false;
		}
		ulong extendedStyle = (ulong)Win32NativeApi.GetWindowLongPtr(window, -20);
		if ((extendedStyle & 0x20) != 0L || (extendedStyle & 0x80) != 0L)
		{
			return false;
		}
		if (Win32NativeApi.DwmGetWindowAttribute(window, 14u, out var cloaked, 4) == 0 && cloaked != 0)
		{
			return false;
		}
		if (!Win32NativeApi.GetWindowRect(window, out NativeRect bounds) || bounds.Width <= 0 || bounds.Height <= 0)
		{
			return false;
		}
		if ((knownIgnoredClass ?? IsIgnoredWindowClass(ReadWindowClassName(window))))
		{
			return false;
		}
		processName = knownProcess ?? GetProcessNameCached(processId);
		if (processName.Length > 0 && ShellOverlayProcesses.Contains(processName))
		{
			return false;
		}
		return true;
	}

	private string GetProcessNameCached(uint processId)
	{
		long now = Environment.TickCount64;
		if (_processNames.TryGetValue(processId, out var cached) && now < cached.ExpiresAt)
		{
			return cached.Name;
		}
		string name = TaskbarActivator.GetProcessName((int)processId);
		if (_processNames.Count >= 128)
		{
			_processNames.Clear();
		}
		_processNames[processId] = (now + ProcessNameCacheMilliseconds, name);
		return name;
	}

	private bool IsOwnOverlayForeground(nint window)
	{
		if (window == 0)
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(window, out uint processId);
		if (processId != (uint)Environment.ProcessId || !Win32NativeApi.GetWindowRect(window, out NativeRect bounds))
		{
			return false;
		}
		NativeRect monitor = _monitorInfo.Bounds;
		return bounds.Left > monitor.Left || bounds.Top > monitor.Top || bounds.Right < monitor.Right || bounds.Bottom < monitor.Bottom;
	}

	private ReadOnlySpan<char> ReadWindowClassName(nint window)
	{
		if (window == 0)
		{
			return ReadOnlySpan<char>.Empty;
		}
		int length = Win32NativeApi.GetClassName(window, _windowClassBuffer, _windowClassBuffer.Length);
		return length > 0 ? _windowClassBuffer.AsSpan(0, Math.Min(length, _windowClassBuffer.Length)) : ReadOnlySpan<char>.Empty;
	}

	private static bool IsDesktopOrTaskbarClass(ReadOnlySpan<char> windowClass)
	{
		return windowClass.SequenceEqual("Progman")
			|| windowClass.SequenceEqual("WorkerW")
			|| windowClass.SequenceEqual("Shell_TrayWnd")
			|| windowClass.SequenceEqual("Shell_SecondaryTrayWnd");
	}

	private static bool IsDesktopBackgroundClass(ReadOnlySpan<char> windowClass)
	{
		return windowClass.SequenceEqual("Progman") || windowClass.SequenceEqual("WorkerW");
	}

	private static bool IsOwnOverlayClass(ReadOnlySpan<char> windowClass)
	{
		return windowClass.SequenceEqual("Glimbar.Overlay") || windowClass.SequenceEqual("GlimbarDrawer");
	}

	private static bool IsIgnoredWindowClass(ReadOnlySpan<char> windowClass)
	{
		return IsDesktopOrTaskbarClass(windowClass)
			|| windowClass.SequenceEqual("Windows.UI.Core.CoreWindow")
			|| windowClass.SequenceEqual("XamlExplorerHostIslandWindow");
	}

	private bool ShouldHideForWindow(nint window, uint threadId)
	{
		if (Win32NativeApi.IsZoomed(window))
		{
			_wasMaximizedOrSnapped = true;
			return _lastWindowHidesBar = (_lastVisibilityWindow = window) != 0;
		}
		if (IsSnappedWindow(window, threadId))
		{
			_wasMaximizedOrSnapped = true;
			return _lastWindowHidesBar = (_lastVisibilityWindow = window) != 0;
		}
		if (window == _lastVisibilityWindow && _wasMaximizedOrSnapped)
		{
			_lastVisibilityWindow = 0;
		}
		_wasMaximizedOrSnapped = false;
		if (window == _lastVisibilityWindow)
		{
			return _lastWindowHidesBar;
		}
		_lastVisibilityWindow = window;
		nint owner = Win32NativeApi.GetAncestor(window, RootOwner);
		bool maximizedOwner = owner != 0 && owner != window && Win32NativeApi.IsZoomed(owner) && IsOnCurrentMonitor(owner);
		bool lacksCaption = ((ulong)Win32NativeApi.GetWindowLongPtr(window, -16) & CaptionStyle) != CaptionStyle;
		bool maximizedSibling = lacksCaption && !maximizedOwner && HasMaximizedSibling(window);
		_lastWindowHidesBar = VisibilityPolicy.ShouldShowForWindow(false, maximizedOwner, lacksCaption, maximizedSibling);
		return _lastWindowHidesBar;
	}

	private bool IsSnappedWindow(nint window, uint threadId)
	{
		// The caller has already checked visibility, iconic state, monitor and class.
		if (((ulong)Win32NativeApi.GetWindowLongPtr(window, -16) & ThickFrameStyle) == 0L)
		{
			return false;
		}
		if (DwmGetWindowAttribute(window, ExtendedFrameBounds, out var bounds, Marshal.SizeOf<NativeRect>()) != 0 && !Win32NativeApi.GetWindowRect(window, out bounds))
		{
			return false;
		}
		bool verticalOverlap = VisibilityPolicy.RangesOverlapVertically(bounds.Top, bounds.Bottom, _monitorInfo.Bounds.Top, _monitorInfo.Bounds.Bottom);
		if (!verticalOverlap)
		{
			return false;
		}
		bool horizontalOverlap = VisibilityPolicy.RangesOverlapHorizontally(bounds.Left, bounds.Right, _monitorInfo.Bounds.Left, _monitorInfo.Bounds.Right);
		bool? arranged = QueryWindowArrangement(window);
		if (!horizontalOverlap && arranged == false)
		{
			return false;
		}
		return VisibilityPolicy.ShouldShowForForeground(verticalOverlap, horizontalOverlap, arranged, IsMovingOrSizing(window, threadId));
	}

	private static bool? QueryWindowArrangement(nint window)
	{
		return IsWindowArranged is null ? null : IsWindowArranged(window) != 0;
	}

	private static bool IsMovingOrSizing(nint window, uint threadId)
	{
		if (threadId == 0)
			threadId = (uint)Win32NativeApi.GetWindowThreadProcessId(window, out _);
		GuiThreadInfo guiThreadInfo = new GuiThreadInfo
		{
			Size = Marshal.SizeOf<GuiThreadInfo>()
		};
		if (threadId != 0 && GetGUIThreadInfo(threadId, ref guiThreadInfo))
		{
			return (guiThreadInfo.Flags & InMoveSize) != 0;
		}
		return false;
	}

	[DllImport("user32.dll", EntryPoint = "GetGUIThreadInfo")]
	private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint window, uint attribute, out NativeRect bounds, int size);

	private bool HasMaximizedSibling(nint window)
	{
		Win32NativeApi.GetWindowThreadProcessId(window, out var processId);
		if (processId == 0)
		{
			return false;
		}
		_scanSiblingProcessId = processId;
		_scanSiblingWindow = window;
		_scanFoundSibling = false;
		_findMaximizedSiblingCallback ??= OnFindMaximizedSibling;
		Win32NativeApi.EnumWindows(_findMaximizedSiblingCallback, 0);
		return _scanFoundSibling;
	}

	private bool OnFindMaximizedSibling(nint sibling, nint _)
	{
		if (sibling == _scanSiblingWindow || !Win32NativeApi.IsWindowVisible(sibling) || !Win32NativeApi.IsZoomed(sibling))
		{
			return true;
		}
		Win32NativeApi.GetWindowThreadProcessId(sibling, out var siblingProcessId);
		_scanFoundSibling = siblingProcessId == _scanSiblingProcessId && IsOnCurrentMonitor(sibling);
		return !_scanFoundSibling;
	}

	private nint FindTopWindowOnMonitor(double now, out uint threadId)
	{
		threadId = 0;
		if (now - _lastWindowScanAt < WindowScanIntervalSeconds && (_cachedTopWindow == 0 || IsCachedTopWindowCandidate(out threadId)))
		{
			return _cachedTopWindow;
		}
		_lastWindowScanAt = now;
		_scanDesktopWindow = TopmostWindowPlacement.GetVisibleDesktopWindow();
		_scanTopWindow = 0;
		_findTopWindowCallback ??= OnFindTopWindow;
		Win32NativeApi.EnumWindows(_findTopWindowCallback, 0);
		if (_scanTopWindow == 0)
		{
			_cachedTopWindowProcessId = 0;
			_cachedTopWindowThreadId = 0;
			_cachedTopWindowProcess = "";
		}
		threadId = _cachedTopWindowThreadId;
		return _cachedTopWindow = _scanTopWindow;
	}

	private bool OnFindTopWindow(nint window, nint _)
	{
		if (!Win32NativeApi.IsWindowVisible(window) || Win32NativeApi.IsIconic(window))
		{
			return true;
		}
		ReadOnlySpan<char> windowClass = ReadWindowClassName(window);
		if (window == _scanDesktopWindow || IsDesktopBackgroundClass(windowClass))
		{
			return false;
		}
		if (!IsAutoHideCandidate(window, out string processName, out uint processId, out uint threadId, knownIgnoredClass: IsIgnoredWindowClass(windowClass)))
		{
			return true;
		}
		_scanTopWindow = window;
		_cachedTopWindowProcess = processName;
		_cachedTopWindowProcessId = processId;
		_cachedTopWindowThreadId = threadId;
		return false;
	}

	private bool IsCachedTopWindowCandidate(out uint threadId)
	{
		threadId = (uint)Win32NativeApi.GetWindowThreadProcessId(_cachedTopWindow, out uint processId);
		string? cachedProcess = processId != 0 && processId == _cachedTopWindowProcessId ? _cachedTopWindowProcess : null;
		return IsAutoHideCandidate(_cachedTopWindow, out _, out _, out threadId, cachedProcess, knownProcessId: processId, knownThreadId: threadId);
	}

	private bool IsOnCurrentMonitor(nint window)
	{
		return _monitorHandle != 0 && Win32NativeApi.MonitorFromWindow(window, 2u) == _monitorHandle;
	}

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int IsWindowArrangedProc(nint window);

	private struct GuiThreadInfo
	{
		public int Size;
		public uint Flags;
		public nint ActiveWindow;
		public nint FocusWindow;
		public nint CaptureWindow;
		public nint MenuOwnerWindow;
		public nint MoveSizeWindow;
		public nint CaretWindow;
		public NativeRect CaretBounds;
	}
}
