using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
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
	private nint _lastVisibilityWindow;
	private bool _lastWindowHidesBar;
	private bool _wasMaximizedOrSnapped;
	private const uint RootOwner = 3u;
	private const ulong CaptionStyle = 0xC00000;
	private const uint ExtendedFrameBounds = 9u;

	private static readonly HashSet<string> IgnoredWindowClasses = new HashSet<string>
	{
		"Progman",
		"WorkerW",
		"Shell_TrayWnd",
		"Shell_SecondaryTrayWnd",
		"Windows.UI.Core.CoreWindow",
		"XamlExplorerHostIslandWindow"
	};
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
	private double _lastWindowScanAt;
	private const double WindowScanIntervalSeconds = 0.25;
	private nint _visibilityProbeWindow;
	private string _visibilityProbeClass = "";
	private string _visibilityProbeProcess = "";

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
		_overlayWindow.SetVisible(false);
		if (_backdropCapture != null)
		{
			_backdropCapture.SetPaused(true);
		}
	}

	private void ShowWindow()
	{
		_waitingForFirstFrame = false;
		_overlayWindow.SetVisible(true);
	}

	private int GetRevealTravelPixels()
	{
		return Math.Min(IsVertical() ? GetWindowWidthPixels() : GetWindowHeightPixels(), _stripThicknessPixels + (int)MathF.Ceiling(RevealPaddingDip * DpiScale));
	}

	private void UpdateAutoHide(PixelPoint cursor, double now)
	{
		nint foreground = Win32NativeApi.GetForegroundWindow();
		if (foreground != _visibilityProbeWindow)
		{
			_visibilityProbeWindow = foreground;
			_visibilityProbeClass = foreground != 0 ? GetWindowClassName(foreground) : "";
			_visibilityProbeProcess = foreground != 0 ? TaskbarActivator.GetProcessName(foreground) : "";
		}
		bool shellUiForeground = _visibilityProbeProcess.Length > 0 && ShellOverlayProcesses.Contains(_visibilityProbeProcess);
		bool shellForeground = shellUiForeground || IsDesktopOrTaskbarClass(_visibilityProbeClass);
		bool ownOverlayForeground = IsOwnOverlayForeground(foreground, _visibilityProbeClass);
		nint candidate = 0;
		if (shellUiForeground)
		{
			_hasMaximizedWindow = false;
			_wasMaximizedOrSnapped = false;
		}
		else if (!ownOverlayForeground && IsAutoHideCandidate(foreground, _visibilityProbeClass, _visibilityProbeProcess, allowOwnWindow: true))
		{
			candidate = foreground;
		}
		else if (!TopmostWindowPlacement.IsShowDesktopActive)
		{
			candidate = FindTopWindowOnMonitor(now);
		}
		if (!shellUiForeground)
		{
			_hasMaximizedWindow = candidate != 0 && ShouldHideForWindow(candidate);
		}
		if (_hasMaximizedWindow)
		{
			_lastMaximizedAt = now;
		}
		bool showOverShell = VisibilityPolicy.ShouldShowOverShell(candidate != 0, shellForeground, IsMenuOrFlyoutOpen);
		SKRect bounds = GetBarBounds();
		float margin = AutoHideMarginDip * DpiScale;
		var (x, y) = ScreenToBarPixels(cursor.X, cursor.Y);
		bool withinWidth = x >= bounds.Left * DpiScale - margin && x <= bounds.Right * DpiScale + margin;
		int depth = _overlayDepthPixels;
		bool atEdge = withinWidth && y >= (float)(depth - RevealEdgePixels) && y < (float)depth;
		bool nearStrip = withinWidth && y >= (float)(depth - _stripThicknessPixels) - margin / 4f && y < (float)depth;
		if (VisibilityPolicy.ShouldKeepShowing(!_hidden, atEdge, nearStrip) || HasPointerInteraction() || IsMenuOrFlyoutOpen || showOverShell)
		{
			_lastKeepVisibleAt = now;
		}
		UpdateVisibility();
	}

	private bool IsAutoHideCandidate(nint window, string? knownClass = null, string? knownProcess = null, bool allowOwnWindow = false)
	{
		if (window == 0 || !Win32NativeApi.IsWindowVisible(window) || Win32NativeApi.IsIconic(window) || !IsOnCurrentMonitor(window))
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(window, out uint processId);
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
		string windowClass = knownClass ?? GetWindowClassName(window);
		if (IgnoredWindowClasses.Contains(windowClass))
		{
			return false;
		}
		string processName = knownProcess ?? TaskbarActivator.GetProcessName(window);
		if (processName.Length > 0 && ShellOverlayProcesses.Contains(processName))
		{
			return false;
		}
		return true;
	}

	private bool IsOwnOverlayForeground(nint window, string windowClass)
	{
		if (window == 0 || windowClass is not ("Glimbar.Overlay" or "GlimbarDrawer"))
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

	private static string GetWindowClassName(nint window)
	{
		char[] className = new char[64];
		int length = Win32NativeApi.GetClassName(window, className, className.Length);
		return length > 0 ? new string(className, 0, length) : "";
	}

	private static bool IsDesktopOrTaskbarClass(string windowClass)
	{
		return windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
	}

	private bool ShouldHideForWindow(nint window)
	{
		if (Win32NativeApi.IsZoomed(window))
		{
			_wasMaximizedOrSnapped = true;
			return _lastWindowHidesBar = (_lastVisibilityWindow = window) != 0 && IsOnCurrentMonitor(window);
		}
		if (IsSnappedWindow(window))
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

	private bool IsSnappedWindow(nint window)
	{
		if (!IsOnCurrentMonitor(window) || Win32NativeApi.IsIconic(window))
		{
			return false;
		}
		char[] className = new char[64];
		int length = Win32NativeApi.GetClassName(window, className, className.Length);
		if (length > 0 && IgnoredWindowClasses.Contains(new string(className, 0, length)))
		{
			return false;
		}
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
		return VisibilityPolicy.ShouldShowForForeground(verticalOverlap, horizontalOverlap, QueryWindowArrangement(window), IsMovingOrSizing(window));
	}

	private static bool? QueryWindowArrangement(nint window)
	{
		return IsWindowArranged is null ? null : IsWindowArranged(window) != 0;
	}

	private static bool IsMovingOrSizing(nint window)
	{
		uint threadId = Win32NativeApi.GetWindowThreadProcessId(window, out var _);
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
		bool found = false;
		Win32NativeApi.EnumWindows((nint sibling, nint _) =>
		{
			if (sibling == window || !Win32NativeApi.IsWindowVisible(sibling) || !Win32NativeApi.IsZoomed(sibling))
			{
				return true;
			}
			Win32NativeApi.GetWindowThreadProcessId(sibling, out var siblingProcessId);
			found = siblingProcessId == processId && IsOnCurrentMonitor(sibling);
			return !found;
		}, 0);
		return found;
	}

	private nint FindTopWindowOnMonitor(double now)
	{
		if (now - _lastWindowScanAt < WindowScanIntervalSeconds && (_cachedTopWindow == 0 || IsAutoHideCandidate(_cachedTopWindow)))
		{
			return _cachedTopWindow;
		}
		_lastWindowScanAt = now;
		nint desktopWindow = TopmostWindowPlacement.GetVisibleDesktopWindow();
		nint topWindow = 0;
		Win32NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (!Win32NativeApi.IsWindowVisible(window) || Win32NativeApi.IsIconic(window))
			{
				return true;
			}
			string windowClass = GetWindowClassName(window);
			if (window == desktopWindow || windowClass is "Progman" or "WorkerW")
			{
				return false;
			}
			if (!IsAutoHideCandidate(window, windowClass))
			{
				return true;
			}
			topWindow = window;
			return false;
		}, 0);
		return _cachedTopWindow = topWindow;
	}

	private bool IsOnCurrentMonitor(nint window)
	{
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromWindow(window, 2u), ref monitorInfo) && monitorInfo.Bounds.Left == _monitorInfo.Bounds.Left)
		{
			return monitorInfo.Bounds.Top == _monitorInfo.Bounds.Top;
		}
		return false;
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
