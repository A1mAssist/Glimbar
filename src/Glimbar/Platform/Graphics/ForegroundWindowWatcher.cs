using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Graphics;

internal sealed class ForegroundWindowWatcher : IDisposable
{
	private const int InitialDebounceMs = 140;

	private const int FollowUpDebounceMs = 380;

	private const int TopEdgeTolerancePixels = 8;

	[ThreadStatic]
	private static char[]? _classBuffer;

	private static readonly string[] _ignoredShellProcesses = new string[6]
	{
		"startmenuexperiencehost",
		"searchhost",
		"searchui",
		"searchapp",
		"shellexperiencehost",
		"textinputhost"
	};

	private readonly Win32NativeApi.WinEventProc _winEventProc;
	private readonly ForegroundWindowWatcher? _eventSource;
	private event Action<uint>? SecondaryWindowEvent;

	private string _occlusionDescription = "";

	private nint[] _winEventHooks = [];

	private readonly Lock _gate = new Lock();

	private readonly Timer _debounceTimer;

	private int _pendingCallbacks;

	private NativeRect _taskbarBounds;

	private nint _primaryMonitor;

	private nint _watchedHwnd;

	private long _lastEventTicks;

	private static readonly long _eventCoalesceTicks = Stopwatch.Frequency / 20;

	private long _lastFullscreenTicks;

	private static readonly long _fullscreenCoalesceTicks = Stopwatch.Frequency / 4;

	private long _lastOcclusionTicks;

	private static readonly long _occlusionWindowTicks = Stopwatch.Frequency;

	private static readonly long _coveredCoalesceTicks = Stopwatch.Frequency / 5;

	private static readonly long _shellStatePollTicks = Stopwatch.Frequency / 2;

	private long _lastShellStateTicks;

	private long _lastOrderEventTicks;

	private bool _coveredSticky;

	private nint _foregroundHwnd;

	private NativeRect _foregroundRect;

	private int _lastShellNotificationState;

	private nint _popupHwnd;

	private NativeRect _popupRect;

	private nint _cachedProcessHwnd;

	private string _cachedProcessName = "";

	private string _cachedExecutablePath = "";

	private string _cachedWindowClass = "";

	private string _cachedPublisher = "";

	private readonly Dictionary<string, string> _publisherByPath = new(StringComparer.OrdinalIgnoreCase);

	public Occlusion CurrentOcclusion { get; private set; }

	public bool ExclusiveFullscreen { get; private set; }

	public string TopWindowProcessName { get; private set; } = "";

	public int TopWindowProcessId { get; private set; }

	public string OccludingProcessName { get; private set; } = "";

	public string OccludingExecutablePath { get; private set; } = "";

	public string OccludingWindowClass { get; private set; } = "";

	public string OccludingPublisher { get; private set; } = "";

	private string _occludingWindowProcessName = "";

	private string _occludingWindowExecutablePath = "";

	private string _occludingWindowClass = "";

	private string _occludingWindowPublisher = "";

	private bool _alwaysOnTop;

	public string ForegroundProcessName { get; private set; } = "";

	public string ForegroundExecutablePath { get; private set; } = "";

	public string ForegroundWindowClass { get; private set; } = "";

	public string ForegroundPublisher { get; private set; } = "";

	public int ForegroundPid { get; private set; }

	public bool ForegroundIsGame { get; private set; }

	public bool ForegroundIsFullscreen { get; private set; }

	public bool ForegroundIsMaximized { get; private set; }

	public NativeRect ForegroundBounds { get; private set; }

	private bool _foregroundIsDesktopOrOnAnotherMonitor;

	private bool _foregroundIsDesktop;

	private bool _ownOverlayForeground;

	private bool _fullscreenBehindOwnOverlay;

	public bool OwnOverlayForeground => _ownOverlayForeground;

	public event Action<Occlusion>? OcclusionChanged;

	public event Action? ForegroundChanged;

	public event Action? TopmostOrderChanged;

	private const uint MoveSizeEnd = 11u;

	private const uint MinimizeStart = 22u;

	private int _fullscreenProcessId;

	public bool IsForegroundGameOrWindowOwner()
	{
		if (HasFullscreenContentInFront())
		{
			return true;
		}
		if (_ownOverlayForeground)
		{
			return _fullscreenBehindOwnOverlay;
		}
		return WindowStatePredicate.IsVisibleOrRelatedWindow(ForegroundIsGame, ForegroundPid, TopWindowProcessId, GetFullscreenProcessId());
	}

	public bool IsForegroundDesktopOrOnAnotherMonitor()
	{
		return _foregroundIsDesktopOrOnAnotherMonitor;
	}

	private void SetForegroundDesktopOrOnAnotherMonitor(bool isDesktopOrOnAnotherMonitor)
	{
		_foregroundIsDesktopOrOnAnotherMonitor = isDesktopOrOnAnotherMonitor;
	}

	public bool ShouldTrackFullscreenContent()
	{
		if (HasFullscreenContentInFront())
		{
			return true;
		}
		if (_ownOverlayForeground)
		{
			return _fullscreenBehindOwnOverlay;
		}
		return WindowStatePredicate.ShouldTrackWindow(ForegroundIsGame, ForegroundPid, TopWindowProcessId, GetFullscreenProcessId(), IsForegroundDesktopOrOnAnotherMonitor(), TopmostWindowPlacement.IsShowDesktopActive);
	}

	private bool HasFullscreenContentInFront()
	{
		int fullscreenProcessId = GetFullscreenProcessId();
		return !TopmostWindowPlacement.IsShowDesktopActive
			&& CurrentOcclusion == Occlusion.Fullscreen
			&& fullscreenProcessId != 0
			&& fullscreenProcessId != Environment.ProcessId
			&& ForegroundCanExposeFullscreenBehind();
	}

	private bool ForegroundCanExposeFullscreenBehind()
	{
		if (_foregroundHwnd == 0 || _ownOverlayForeground || _foregroundIsDesktop)
		{
			return true;
		}
		if (ReadWindowClass(_foregroundHwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
		{
			return true;
		}
		return Array.IndexOf(_ignoredShellProcesses, ForegroundProcessName) >= 0;
	}

	public nint ForegroundHwnd => _foregroundHwnd;

	public bool HasSettled()
	{
		return Volatile.Read(in _pendingCallbacks) <= 0;
	}

	public ForegroundWindowWatcher(ForegroundWindowWatcher? eventSource = null)
	{
		_winEventProc = OnWinEvent;
		_debounceTimer = new Timer(OnDebounceTick, null, -1, -1);
		// WinEvent hooks are global. Keep the four hooks on the primary window's thread,
		// but calculate occlusion and settle it independently for each monitor.
		_eventSource = eventSource;
		if (eventSource != null) eventSource.SecondaryWindowEvent += DispatchWindowEvent;
	}

	private nint HookWinEvent(uint eventMin, uint eventMax)
	{
		return Win32NativeApi.SetWinEventHook(eventMin, eventMax, 0, _winEventProc, 0u, 0u, 2u);
	}

	private static bool IsWindowChangeEvent(uint eventId)
	{
		if (eventId == 3 || eventId == 11 || eventId - 22 <= 1)
		{
			return true;
		}
		return false;
	}

	public void WatchBounds(NativeRect watchedBounds, nint hwnd)
	{
		using (_gate.EnterScope())
		{
			if (_eventSource == null && _winEventHooks.Length == 0)
			{
				_winEventHooks = [HookWinEvent(3u, 3u), HookWinEvent(11u, 11u),
					HookWinEvent(22u, 23u), HookWinEvent(0x8002u, 0x8004u)];
			}
			_taskbarBounds = watchedBounds;
			_watchedHwnd = hwnd;
			_primaryMonitor = Win32NativeApi.MonitorFromPoint(new PixelPoint
			{
				X = (watchedBounds.Left + watchedBounds.Right) / 2,
				Y = (watchedBounds.Top + watchedBounds.Bottom) / 2
			}, 2u);
		}
		RefreshOcclusion(true);
	}

	private void OnWinEvent(nint hook, uint eventId, nint hwnd, int objectId, int childId, uint threadId, uint time)
	{
		if (objectId != 0)
		{
			return;
		}
		bool orderEvent = eventId is >= 0x8002u and <= 0x8004u;
		if (!orderEvent && !IsWindowChangeEvent(eventId))
			return;
		try
		{
			if (orderEvent)
			{
				if (hwnd == 0 || GetAncestor(hwnd, 2u) != hwnd)
					return;
				long timestamp = Stopwatch.GetTimestamp();
				if (timestamp - _lastOrderEventTicks < _eventCoalesceTicks)
					return;
				_lastOrderEventTicks = timestamp;
			}
			DispatchWindowEvent(eventId);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"Foreground watch, event 0x{eventId:X4}: {exception}");
		}
	}

	internal void DispatchWindowEvent(uint eventId)
	{
		try
		{
			if (IsWindowChangeEvent(eventId))
			{
				if (eventId == 3) ForegroundChanged?.Invoke();
				RefreshOcclusion(false);
				ScheduleForegroundRefresh();
			}
			TopmostOrderChanged?.Invoke();
		}
		catch (Exception exception)
		{
			// One monitor going away must not prevent the others from getting the event.
			PlatformLog.Log($"Foreground watch, event 0x{eventId:X4}: {exception}");
		}
		SecondaryWindowEvent?.Invoke(eventId);
	}

	private void ScheduleForegroundRefresh()
	{
		Volatile.Write(ref _pendingCallbacks, 2);
		ScheduleDebounce(140);
	}

	private void ScheduleDebounce(int delayMs)
	{
		try
		{
			_debounceTimer.Change(delayMs, Timeout.Infinite);
		}
		catch (ObjectDisposedException)
		{
			Interlocked.Exchange(ref _pendingCallbacks, 0);
		}
	}

	private void OnDebounceTick(object? state)
	{
		try
		{
			RefreshOcclusion(true);
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Foreground watch, settle pass: " + exception);
		}
		if (Interlocked.Decrement(ref _pendingCallbacks) > 0)
		{
			ScheduleDebounce(380);
		}
	}

	public void PollForOcclusionChanges()
	{
		long timestamp = Stopwatch.GetTimestamp();
		if (timestamp - _lastFullscreenTicks < _fullscreenCoalesceTicks)
		{
			return;
		}
		_lastFullscreenTicks = timestamp;
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect bounds);
		bool windowChanged;
		bool needsOcclusionPoll;
		int lastNotificationState;
		using (_gate.EnterScope())
		{
			windowChanged = foregroundWindow != _foregroundHwnd || !RectEquals(in bounds, in _foregroundRect) || HasPopupMoved();
			needsOcclusionPoll = CurrentOcclusion == Occlusion.Fullscreen || (CurrentOcclusion == Occlusion.Covered && _coveredSticky) || _alwaysOnTop || _ownOverlayForeground;
			lastNotificationState = _lastShellNotificationState;
		}
		if (!windowChanged)
		{
			if (!needsOcclusionPoll)
			{
				return;
			}
			long pollIntervalTicks = ((_foregroundIsDesktop || _ownOverlayForeground) ? _coveredCoalesceTicks : _occlusionWindowTicks);
			if (timestamp - _lastOcclusionTicks >= pollIntervalTicks)
			{
				_lastOcclusionTicks = timestamp;
				_lastShellStateTicks = timestamp;
				RefreshOcclusion(true);
				return;
			}
			if (timestamp - _lastShellStateTicks < _shellStatePollTicks)
			{
				return;
			}
			_lastShellStateTicks = timestamp;
			if (GetShellNotificationState() == lastNotificationState)
			{
				return;
			}
			_lastOcclusionTicks = timestamp;
		}
		RefreshOcclusion(true);
	}

	private bool HasPopupMoved()
	{
		if (_popupHwnd == 0 || _popupHwnd == _foregroundHwnd)
		{
			return false;
		}
		if (Win32NativeApi.IsWindowVisible(_popupHwnd) && Win32NativeApi.GetWindowRect(_popupHwnd, out NativeRect bounds))
		{
			return !RectEquals(in bounds, in _popupRect);
		}
		return true;
	}

	private void SetPopupWindow(nint hwnd, in NativeRect rect, string title)
	{
		_occludingWindowProcessName = title;
		var identity = ReadWindowIdentity(hwnd);
		_occludingWindowExecutablePath = identity.ExecutablePath;
		_occludingWindowClass = identity.WindowClass;
		_occludingWindowPublisher = identity.Publisher;
		_popupHwnd = hwnd;
		_popupRect = rect;
	}

	public void RefreshOcclusion(bool force = false)
	{
		string? description = null;
		Occlusion occlusion;
		using (_gate.EnterScope())
		{
			long timestamp = Stopwatch.GetTimestamp();
			if (!force && timestamp - _lastEventTicks < _eventCoalesceTicks)
			{
				return;
			}
			_lastEventTicks = timestamp;
			string previousTopProcess = TopWindowProcessName;
			string previousForegroundProcess = ForegroundProcessName;
			string previousForegroundPath = ForegroundExecutablePath;
			string previousForegroundClass = ForegroundWindowClass;
			string previousForegroundPublisher = ForegroundPublisher;
			string previousOccludingProcess = OccludingProcessName;
			string previousOccludingPath = OccludingExecutablePath;
			string previousOccludingClass = OccludingWindowClass;
			string previousOccludingPublisher = OccludingPublisher;
			bool previousOwnOverlayForeground = _ownOverlayForeground;
			bool previousFullscreenBehindOwnOverlay = _fullscreenBehindOwnOverlay;
			occlusion = RecomputeOcclusion();
			OccludingProcessName = _occludingWindowProcessName;
			OccludingExecutablePath = _occludingWindowExecutablePath;
			OccludingWindowClass = _occludingWindowClass;
			OccludingPublisher = _occludingWindowPublisher;
			if (occlusion == CurrentOcclusion && previousTopProcess == TopWindowProcessName && previousForegroundProcess == ForegroundProcessName && previousOccludingProcess == OccludingProcessName
				&& previousForegroundPath == ForegroundExecutablePath && previousForegroundClass == ForegroundWindowClass
				&& previousForegroundPublisher == ForegroundPublisher && previousOccludingPath == OccludingExecutablePath
				&& previousOccludingClass == OccludingWindowClass && previousOccludingPublisher == OccludingPublisher
				&& previousOwnOverlayForeground == _ownOverlayForeground && previousFullscreenBehindOwnOverlay == _fullscreenBehindOwnOverlay)
			{
				return;
			}
			if (occlusion != CurrentOcclusion && occlusion != Occlusion.Clear)
			{
				description = _occlusionDescription;
			}
			CurrentOcclusion = occlusion;
		}
		if (description != null)
		{
			PlatformLog.Log($"Island {occlusion}: {description}");
		}
		OcclusionChanged?.Invoke(occlusion);
	}

	private Occlusion RecomputeOcclusion()
	{
		_coveredSticky = false;
		_occludingWindowProcessName = "";
		_occludingWindowExecutablePath = "";
		_occludingWindowClass = "";
		_occludingWindowPublisher = "";
		_popupHwnd = 0;
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect bounds);
		_foregroundHwnd = foregroundWindow;
		_foregroundRect = bounds;
		ForegroundBounds = bounds;
		_lastShellNotificationState = GetShellNotificationState();
		ExclusiveFullscreen = _lastShellNotificationState == 3 && IsOnPrimaryMonitor(foregroundWindow);
		var foregroundIdentity = ReadWindowIdentity(foregroundWindow);
		ForegroundProcessName = foregroundIdentity.ProcessName;
		ForegroundExecutablePath = foregroundIdentity.ExecutablePath;
		ForegroundWindowClass = foregroundIdentity.WindowClass;
		ForegroundPublisher = foregroundIdentity.Publisher;
		Win32NativeApi.GetWindowThreadProcessId(foregroundWindow, out var foregroundProcessId);
		ForegroundPid = (int)foregroundProcessId;
		_ownOverlayForeground = IsOwnOverlayWindow(foregroundWindow);
		_fullscreenBehindOwnOverlay = _ownOverlayForeground && HasFullscreenForeignWindowBehindOwnOverlay();
		ForegroundIsGame = !Win32NativeApi.IsIconic(foregroundWindow) && IsOnPrimaryMonitor(foregroundWindow) && GameProcessDetector.IsGameProcess(ForegroundPid, ForegroundProcessName, foregroundWindow);
		ForegroundIsMaximized = Win32NativeApi.IsZoomed(foregroundWindow);
		ForegroundIsFullscreen = !Win32NativeApi.IsIconic(foregroundWindow) && IsOnPrimaryMonitor(foregroundWindow)
			&& (ExclusiveFullscreen || (CoversMonitor(foregroundWindow, in bounds)
				&& (!ForegroundIsMaximized || IsRectEqualMonitor(foregroundWindow, in bounds))));
		_foregroundIsDesktop = foregroundWindow != 0 && IsDesktopWindowClass(foregroundWindow);
		SetForegroundDesktopOrOnAnotherMonitor(_foregroundIsDesktop || (foregroundWindow != 0 && _primaryMonitor != 0 && !IsOnPrimaryMonitor(foregroundWindow)));
		var (topWindow, topBounds, edgeOwner, edgeBounds) = FindTopWindowAndEdgeOwner();
		if (topWindow == 0)
		{
			TopWindowProcessName = "";
			TopWindowProcessId = 0;
			return Occlusion.Clear;
		}
		var (occlusion, topProcess) = ClassifyWindowOcclusion(topWindow, in topBounds);
		TopWindowProcessName = topProcess;
		_occlusionDescription = DescribeWindow(topWindow, in topBounds, topProcess);
		Win32NativeApi.GetWindowThreadProcessId(topWindow, out var topProcessId);
		TopWindowProcessId = (int)topProcessId;
		if (topProcessId == (uint)Environment.ProcessId)
		{
			return Occlusion.Clear;
		}
		if (occlusion != Occlusion.Clear)
		{
			SetPopupWindow(topWindow, in topBounds, topProcess);
		}
		if (IsOnPrimaryMonitor(foregroundWindow) && _lastShellNotificationState is 3 or 4)
		{
			return Occlusion.Fullscreen;
		}
		if (_lastShellNotificationState == 2 && IsOnPrimaryMonitor(topWindow) && IsRectEqualMonitor(topWindow, in topBounds) && !HasMaximizedWindowFrame(topWindow))
		{
			return Occlusion.Fullscreen;
		}
		if (occlusion == Occlusion.Clear && edgeOwner != 0 && topProcess.Length > 0)
		{
			var (edgeOcclusion, edgeProcess) = ClassifyWindowOcclusion(edgeOwner, in edgeBounds);
			if (edgeOcclusion != Occlusion.Clear)
			{
				SetPopupWindow(edgeOwner, in edgeBounds, edgeProcess);
			}
			if (edgeOcclusion == Occlusion.Covered)
			{
				_occlusionDescription = DescribeWindow(edgeOwner, in edgeBounds, edgeProcess) + ", under a floating window of " + topProcess;
				_coveredSticky = true;
				return Occlusion.Covered;
			}
		}
		return occlusion;
	}

	private bool IsRectAboveTaskbar(nint hwnd, in NativeRect rect)
	{
		if (!Win32NativeApi.IsZoomed(hwnd))
		{
			return rect.Top <= _taskbarBounds.Top + 8;
		}
		return true;
	}

	private static bool IsRectEqualMonitor(nint hwnd, in NativeRect rect)
	{
		nint monitor = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo) && Math.Abs(rect.Left - monitorInfo.Bounds.Left) <= 2 && Math.Abs(rect.Top - monitorInfo.Bounds.Top) <= 2 && Math.Abs(rect.Right - monitorInfo.Bounds.Right) <= 2)
		{
			return Math.Abs(rect.Bottom - monitorInfo.Bounds.Bottom) <= 2;
		}
		return false;
	}

	private static bool HasExcessTopOverhang(nint hwnd, in NativeRect rect)
	{
		nint monitor = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo))
		{
			return false;
		}
		int topOverhang = monitorInfo.Bounds.Top - rect.Top;
		int sideOverhang = Math.Max(monitorInfo.Bounds.Left - rect.Left, rect.Right - monitorInfo.Bounds.Right);
		return topOverhang > sideOverhang + 2;
	}

	internal static bool HasMaximizedWindowFrame(nint hwnd)
	{
		return WindowStyleFlags.IsAltTabWindow(Win32NativeApi.IsZoomed(hwnd), Win32NativeApi.GetWindowLongPtr(hwnd, -16));
	}

	private static bool HasResizableFrame(nint hwnd)
	{
		return ((ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -16) & 0x40000uL) != 0;
	}

	private static bool CoversMonitor(nint hwnd, in NativeRect rect)
	{
		nint monitor = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo) && rect.Left <= monitorInfo.Bounds.Left && rect.Top <= monitorInfo.Bounds.Top && rect.Right >= monitorInfo.Bounds.Right)
		{
			return rect.Bottom >= monitorInfo.Bounds.Bottom;
		}
		return false;
	}

	private static int GetShellNotificationState()
	{
		if (Win32NativeApi.SHQueryUserNotificationState(out int state) != 0)
		{
			return 0;
		}
		return state;
	}

	private static bool IsOwnOverlayWindow(nint hwnd)
	{
		if (hwnd == 0 || !Win32NativeApi.IsWindowVisible(hwnd) || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
		if (processId != (uint)Environment.ProcessId)
		{
			return false;
		}
		if (ReadWindowClass(hwnd) is not ("Glimbar.Overlay" or "GlimbarDrawer"))
		{
			return false;
		}
		// A normal app window or the tour covers the screen and is the real foreground surface.
		return !CoversMonitor(hwnd, in bounds);
	}

	private bool HasFullscreenForeignWindowBehindOwnOverlay()
	{
		bool decided = false;
		bool fullscreen = false;
		Win32NativeApi.EnumWindows((nint hwnd, nint _) =>
		{
			if (hwnd == _watchedHwnd || !Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd))
			{
				return true;
			}
			Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
			if (processId == 0 || processId == (uint)Environment.ProcessId)
			{
				return true;
			}
			ulong extendedStyle = (ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20);
			if ((extendedStyle & 0x20) != 0L || IsTopmostScreenshotTool(hwnd) || IsWindowCloaked(hwnd)
				|| !Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds) || bounds.Width <= 0 || bounds.Height <= 0 || !IsOnPrimaryMonitor(hwnd))
			{
				return true;
			}
			string windowClass = ReadWindowClass(hwnd).ToString();
			if (windowClass is "Progman" or "WorkerW")
			{
				// The desktop is the topmost foreign surface; do not look through it at an older window.
				decided = true;
				fullscreen = false;
				return false;
			}
			if (windowClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
			{
				return true;
			}
			if (Array.IndexOf(_ignoredShellProcesses, GetProcessNameForWindow(hwnd)) >= 0)
			{
				return true;
			}
			if (windowClass is "CEF-OSC-WIDGET" or "DiscordOverlay" or "XboxGameBarOverlay")
			{
				return true;
			}
			bool coversMonitor = CoversMonitor(hwnd, in bounds);
			if (!coversMonitor && (((extendedStyle & 0x80) != 0L) || IsOverlayByClassOrStyle(hwnd)))
			{
				return true;
			}
			decided = true;
			fullscreen = coversMonitor
				&& (_lastShellNotificationState is 3 or 4
					|| (!Win32NativeApi.IsZoomed(hwnd) && (IsRectEqualMonitor(hwnd, in bounds) || !HasResizableFrame(hwnd) || HasExcessTopOverhang(hwnd, in bounds))));
			return false;
		}, 0);
		return decided && fullscreen;
	}

	public int GetFullscreenProcessId()
	{
		return _fullscreenProcessId;
	}

	private void SetFullscreenProcessId(int processId)
	{
		_fullscreenProcessId = processId;
	}

	private (nint Window, NativeRect Rect, nint EdgeOwner, NativeRect EdgeOwnerRect) FindTopWindowAndEdgeOwner()
	{
		nint desktopWindow = TopmostWindowPlacement.GetVisibleDesktopWindow();
		if (desktopWindow != 0 && !IsDesktopWindowClass(_foregroundHwnd) && TopmostWindowPlacement.IsDesktopAboveWindow(_foregroundHwnd))
		{
			desktopWindow = 0;
		}
		_alwaysOnTop = false;
		nint topWindow = 0;
		NativeRect topBounds = default;
		nint edgeOwner = 0;
		NativeRect edgeBounds = default;
		nint fullscreenWindow = 0;
		bool reachedDesktop = false;
		Win32NativeApi.EnumWindows((nint hwnd, nint lParam) =>
		{
			if (hwnd == _watchedHwnd)
			{
				return true;
			}
			if (hwnd == desktopWindow)
			{
				reachedDesktop = true;
			}
			if (!Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd))
			{
				return true;
			}
			if (!Win32NativeApi.GetWindowRect(hwnd, out NativeRect rect))
			{
				return true;
			}
			if (rect.Width <= 0 || rect.Height <= 0)
			{
				return true;
			}
			if (!Intersects(in rect, in _taskbarBounds))
			{
				return true;
			}
			if (IsTaskbarClass(hwnd) || IsWindowCloaked(hwnd) || IsOverlayByClassOrStyle(hwnd) || IsTopmostScreenshotTool(hwnd))
			{
				return true;
			}
			if (((ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20) & 0x20uL) != 0L)
			{
				return true;
			}
			if (reachedDesktop)
			{
				_alwaysOnTop = true;
				return false;
			}
			if (topWindow == 0)
			{
				topWindow = hwnd;
				topBounds = rect;
			}
			else if (edgeOwner == 0 && IsRectAboveTaskbar(hwnd, in rect))
			{
				edgeOwner = hwnd;
				edgeBounds = rect;
			}
			if (IsOnPrimaryMonitor(hwnd) && CoversMonitor(hwnd, in rect) && (!Win32NativeApi.IsZoomed(hwnd) || IsRectEqualMonitor(hwnd, in rect)))
			{
				fullscreenWindow = hwnd;
				return false;
			}
			return true;
		}, 0);
		uint fullscreenProcessId = 0u;
		if (fullscreenWindow != 0)
		{
			Win32NativeApi.GetWindowThreadProcessId(fullscreenWindow, out fullscreenProcessId);
		}
		SetFullscreenProcessId((int)fullscreenProcessId);
		return (Window: topWindow, Rect: topBounds, EdgeOwner: edgeOwner, EdgeOwnerRect: edgeBounds);
	}

	private (Occlusion State, string Process) ClassifyWindowOcclusion(nint hwnd, in NativeRect rect)
	{
		if (hwnd == 0 || hwnd == _watchedHwnd)
		{
			return (State: Occlusion.Clear, Process: "");
		}
		if (IsTaskbarClass(hwnd))
		{
			return (State: Occlusion.Clear, Process: "");
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId);
		if (processId == (uint)Environment.ProcessId)
		{
			return (State: Occlusion.Clear, Process: "");
		}
		string processName = GetProcessNameForWindow(hwnd);
		if (Array.IndexOf(_ignoredShellProcesses, processName) >= 0)
		{
			return (State: Occlusion.Clear, Process: "");
		}
		if (Win32NativeApi.IsIconic(hwnd) || !Win32NativeApi.IsWindowVisible(hwnd) || IsWindowCloaked(hwnd))
		{
			return (State: Occlusion.Clear, Process: processName);
		}
		if (!Win32NativeApi.IsZoomed(hwnd) && IsOnPrimaryMonitor(hwnd) && CoversMonitor(hwnd, in rect) && (IsRectEqualMonitor(hwnd, in rect) || !HasResizableFrame(hwnd) || HasExcessTopOverhang(hwnd, in rect)))
		{
			return (State: Occlusion.Fullscreen, Process: processName);
		}
		return (State: (IsRectAboveTaskbar(hwnd, in rect) && Intersects(in rect, in _taskbarBounds)) ? Occlusion.Covered : Occlusion.Clear, Process: processName);
	}

	private string GetProcessNameForWindow(nint hwnd)
	{
		return ReadWindowIdentity(hwnd).ProcessName;
	}

	private (string ProcessName, string ExecutablePath, string WindowClass, string Publisher) ReadWindowIdentity(nint hwnd)
	{
		if (hwnd == _cachedProcessHwnd)
			return (_cachedProcessName, _cachedExecutablePath, _cachedWindowClass, _cachedPublisher);
		_cachedProcessHwnd = hwnd;
		_cachedProcessName = "";
		_cachedExecutablePath = "";
		_cachedWindowClass = "";
		_cachedPublisher = "";
		if (hwnd == 0)
			return ("", "", "", "");
		_cachedWindowClass = ReadWindowClass(hwnd).ToString();
		try
		{
			Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId);
			if (processId != 0)
			{
				string imagePath = GameProcessDetector.QueryProcessImagePath((int)processId);
				_cachedExecutablePath = imagePath;
				if (imagePath.Length > 0)
				{
					_cachedProcessName = Path.GetFileNameWithoutExtension(imagePath).ToLowerInvariant();
					_cachedPublisher = ReadPublisher(imagePath);
				}
				else
				{
					using Process process = Process.GetProcessById((int)processId);
					_cachedProcessName = process.ProcessName.ToLowerInvariant();
				}
			}
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException)
		{
			// The process may exit or deny access after we obtained its window handle.
		}
		return (_cachedProcessName, _cachedExecutablePath, _cachedWindowClass, _cachedPublisher);
	}

	private string ReadPublisher(string imagePath)
	{
		if (_publisherByPath.TryGetValue(imagePath, out string? cached))
			return cached;
		string publisher = "";
		try
		{
			publisher = (FileVersionInfo.GetVersionInfo(imagePath).CompanyName ?? "").Trim();
		}
		catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
		{
		}
		if (_publisherByPath.Count >= 128)
			_publisherByPath.Clear();
		_publisherByPath[imagePath] = publisher;
		return publisher;
	}

	private bool IsOnPrimaryMonitor(nint hwnd)
	{
		if (_primaryMonitor != 0)
		{
			return Win32NativeApi.MonitorFromWindow(hwnd, 2u) == _primaryMonitor;
		}
		return true;
	}

	private static bool IsWindowCloaked(nint hwnd)
	{
		if (Win32NativeApi.DwmGetWindowAttribute(hwnd, 14u, out var cloaked, 4) == 0)
		{
			return cloaked != 0;
		}
		return false;
	}

	private static bool IsTopmostScreenshotTool(nint hwnd)
	{
		return GameWindowDetector.IsTopmostScreenshotTool(hwnd);
	}

	private static bool IsOverlayByClassOrStyle(nint hwnd)
	{
		if (ReadWindowClass(hwnd) is "CEF-OSC-WIDGET" or "DiscordOverlay" or "XboxGameBarOverlay")
		{
			return true;
		}
		ulong extendedStyle = (ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20);
		if ((extendedStyle & 0x80080) != 524416)
		{
			return (extendedStyle & 0x88) == 136;
		}
		return true;
	}

	private string DescribeWindow(nint hwnd, in NativeRect rect, string processName)
	{
		return $"{processName} class {ReadWindowClass(hwnd)} at ({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom}){(Win32NativeApi.IsZoomed(hwnd) ? " maximized" : "")}, island at ({_taskbarBounds.Left},{_taskbarBounds.Top})-({_taskbarBounds.Right},{_taskbarBounds.Bottom}), shell state {_lastShellNotificationState}";
	}

	// Consume immediately: foreground events and the debounce timer each have their own buffer.
	private static ReadOnlySpan<char> ReadWindowClass(nint hwnd)
	{
		char[] buffer = _classBuffer ??= new char[128];
		int length = Win32NativeApi.GetClassName(hwnd, buffer, buffer.Length);
		return buffer.AsSpan(0, Math.Max(0, length));
	}

	private static bool IsDesktopWindowClass(nint hwnd) => ReadWindowClass(hwnd) is "Progman" or "WorkerW";

	private static bool IsTaskbarClass(nint hwnd) =>
		ReadWindowClass(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

	private static bool Intersects(in NativeRect rectA, in NativeRect rectB)
	{
		if (rectA.Left < rectB.Right && rectA.Right > rectB.Left && rectA.Top < rectB.Bottom)
		{
			return rectA.Bottom > rectB.Top;
		}
		return false;
	}

	private static bool RectEquals(in NativeRect rectA, in NativeRect rectB)
	{
		if (rectA.Left == rectB.Left && rectA.Top == rectB.Top && rectA.Right == rectB.Right)
		{
			return rectA.Bottom == rectB.Bottom;
		}
		return false;
	}

	public void Dispose()
	{
		if (_eventSource != null) _eventSource.SecondaryWindowEvent -= DispatchWindowEvent;
		foreach (nint hook in _winEventHooks)
		{
			if (hook != 0)
			{
				Win32NativeApi.UnhookWinEvent(hook);
			}
		}
		_debounceTimer.Dispose();
		System.GC.KeepAlive(_winEventProc);
	}

	[DllImport("user32.dll", EntryPoint = "GetAncestor")]
	private static extern nint GetAncestor(nint hwnd, uint flags);
}
