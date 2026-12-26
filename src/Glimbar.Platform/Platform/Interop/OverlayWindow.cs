using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;

namespace Glimbar.Platform.Interop;

internal sealed class OverlayWindow : IDisposable
{
	private const string WindowClassName = "Glimbar.Overlay";

	private const int ClassAlreadyExists = 1410;

	private static readonly WindowProc WindowProcedure = RouteWindowMessage;

	private static readonly Dictionary<nint, OverlayWindow> WindowsByHandle = new Dictionary<nint, OverlayWindow>();

	private static OverlayWindow? _creatingWindow;

	private static bool _classRegistered;

	private readonly nint _moduleHandle;

	private bool _trackingMouseLeave;

	private bool _clickThrough = true;
	private nint _underlayWindow;

	public nint Handle { get; private set; }

	public int Width { get; private set; }

	public int Height { get; private set; }

	public uint Dpi { get; private set; } = 96u;

	public PixelPoint MousePosition { get; private set; }

	public bool IsMouseOver { get; private set; }

	public bool IsLeftButtonDown { get; private set; }

	public Func<int, int, bool>? ShouldShowHandCursor;

	private static readonly nint ArrowCursor = Win32NativeApi.LoadCursor((nint)0, (nint)32512);

	private static readonly nint HandCursor = Win32NativeApi.LoadCursor((nint)0, (nint)32649);

	public event Action? MouseMoved;

	public event Action? MouseLeft;

	public event Action<bool>? LeftButtonChanged;

	public event Action<nint>? MouseActivating;
	public Func<bool>? KeepForegroundOnClick { get; set; }

	public event Action? RightClicked;

	public event Action? MouseCaptureLost;

	public event Action<int>? MouseWheel;

	public bool UseMouseWheelHook { get; set; }

	private MouseWheelHook? _mouseWheelHook;

	public event Action<int>? HorizontalMouseWheel;

	public event Action? Destroyed;

	public event Action? DisplayChanged;

	public event Action? WallpaperChanged;

	public event Action? WorkAreaChanged;

	public event Action<uint>? DpiChanged;

	public event Action<uint>? TrayIconMessage;

	public event Action? TaskbarCreated;

	public event Action? PowerBroadcast;

	public event Action? SessionEnded;

	public event Action? SessionEndCanceled;

	public event Action? WakeMessageReceived;

	public event Action<int>? HotkeyPressed;

	public event Action? ClipboardUpdated;

	public event Action<int, bool>? KeyDown;

	public Action? CloseRequested { get; set; }

	private uint _appBarMessageId;

	public event Action<int, nint>? AppBarMessage;

	public bool QuitOnDestroy { get; set; } = true;

	public uint SessionEndFlags { get; private set; }

	public Func<int, int, bool>? HitTest { get; set; }

	private const uint NonClientDestroy = 130u;

	private const int MaxVisibleWindowsToCheck = 64;

	private readonly HashSet<nint> _loggedCaptureRestrictedWindows = new HashSet<nint>();

	private const int RaiseRetryDebounceMs = 250;
	private const int RaiseBackoffLimitMs = 4000;
	private const int RaiseBackoffShiftLimit = 4;
	private const int RaiseMaxAttemptsPerEpisode = 4;
	private const int RaiseEpisodePauseMs = 60_000;
	private const int RaiseEpisodeResetMs = 30_000;
	private const int MaxTrackedRaiseWindows = 16;
	private readonly Dictionary<nint, RaiseThrottle> _raiseThrottles = new();

	private sealed class RaiseThrottle
	{
		public long LastAttemptAt;
		public long PausedUntil;
		public int Attempts;
		public int Pauses;
	}

	private MouseMoveWake? _pointerWake;

	private bool _activationEnabled;

	private const nint LeftMouseButton = 1;

	private const nint MinimizeCommand = 61472;

	private const nint SizeMinimized = 1;

	[ThreadStatic]
	private static nint[]? _animationWaitHandles;

	public float GetDpiScale()
	{
		return (float)Dpi / 96f;
	}

	public uint GetAppBarMessageId() => _appBarMessageId;
	public void SetAppBarMessageId(uint messageId) => _appBarMessageId = messageId;

	public OverlayWindow()
	{
		_moduleHandle = Win32NativeApi.GetModuleHandle(null);
	}

	private static nint RouteWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		if (!WindowsByHandle.TryGetValue(hwnd, out OverlayWindow? window))
		{
			if (_creatingWindow == null)
			{
				return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
			}
			window = _creatingWindow;
			WindowsByHandle[hwnd] = window;
		}
		nint messageResult = window.DispatchWindowMessage(hwnd, message, wParam, lParam);
		if (message == NonClientDestroy)
		{
			WindowsByHandle.Remove(hwnd);
		}
		return messageResult;
	}

	public void Create(int x, int y, int width, int height, string? title = null)
	{
		Width = width;
		Height = height;
		if (!_classRegistered)
		{
			WindowClassEx windowClassEx = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(WindowProcedure),
				Instance = _moduleHandle,
				ClassName = WindowClassName,
				Cursor = ArrowCursor
			};
			if (Win32NativeApi.RegisterClassEx(ref windowClassEx) == 0)
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				if (lastWin32Error != ClassAlreadyExists)
				{
					throw new InvalidOperationException($"RegisterClassEx failed: {lastWin32Error}");
				}
			}
			_classRegistered = true;
		}
		_creatingWindow = this;
		try
		{
			Handle = Win32NativeApi.CreateWindowEx(136839336u, WindowClassName, title ?? "Glimbar", 2147483648u, x, y, width, height, 0, 0, _moduleHandle, 0);
		}
		finally
		{
			_creatingWindow = null;
		}
		if (Handle == 0)
		{
			throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
		}
		WindowsByHandle[Handle] = this;
		Win32NativeApi.SetLayeredWindowAttributes(Handle, 0u, byte.MaxValue, 2u);
		int cornerPreference = 1;
		Win32NativeApi.DwmSetWindowAttribute(Handle, 33u, ref cornerPreference, 4);
		Dpi = Win32NativeApi.GetDpiForWindow(Handle);
		Win32NativeApi.ApplyProcessIcons(Handle);
		Win32NativeApi.ShowWindow(Handle, 4);
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		Width = width;
		Height = height;
		Win32NativeApi.SetWindowPos(Handle, Win32NativeApi.TopmostWindow, x, y, width, height, 528u);
		KeepUnderlayBelow();
	}

	public void BringToTop()
	{
		Win32NativeApi.SetWindowPos(Handle, Win32NativeApi.TopmostWindow, 0, 0, 0, 0, 531u);
		KeepUnderlayBelow();
	}

	public void SetUnderlayWindow(nint underlayWindow)
	{
		_underlayWindow = underlayWindow;
		KeepUnderlayBelow();
	}

	private void KeepUnderlayBelow()
	{
		if (_underlayWindow != 0 && Handle != 0)
		{
			// The underlay shares the topmost band and must stay directly under its overlay when the overlay is raised.
			Win32NativeApi.SetWindowPos(_underlayWindow, Handle, 0, 0, 0, 0, 0x0001u | 0x0002u | 0x0010u | 0x0200u);
		}
	}

	public void SetGlobalMouseInput(bool enabled)
	{
		if (Handle == 0 || (enabled ? _pointerWake != null : _pointerWake == null))
			return;
		if (!enabled)
		{
			MouseMoveWake? wake = _pointerWake;
			_pointerWake = null;
			wake?.Dispose();
			return;
		}
		var candidate = new MouseMoveWake(Handle);
		if (candidate.Start())
			_pointerWake = candidate;
		else
		{
			candidate.Dispose();
			PlatformLog.Log("Input: pointer wake is unavailable; pointer polling remains.");
		}
	}

	public bool HasPointerWake => _pointerWake?.IsListening == true;

	public void SetPointerWakeRegions(PixelRect[] regions) => _pointerWake?.SetRegions(regions);

	public bool ShouldBringToTop(int targetProcessId = 0)
	{
		if (!Win32NativeApi.GetWindowRect(Handle, out NativeRect bounds))
		{
			return false;
		}
		nint windowAbove = Win32NativeApi.GetWindow(Handle, 3u);
		int visibleCount = 0;
		while (windowAbove != 0 && visibleCount < MaxVisibleWindowsToCheck)
		{
			if (Win32NativeApi.IsWindowVisible(windowAbove))
			{
				visibleCount++;
				bool isTopmost = (Win32NativeApi.GetWindowLongPtr(windowAbove, -20) & 8) != 0;
				bool overlapsCompactWindow = isTopmost && IsOverlappingCompactWindow(windowAbove, bounds);
				bool overlapsTargetProcess = isTopmost && !overlapsCompactWindow && IsOverlappingProcessWindow(windowAbove, bounds, targetProcessId);
				if (OcclusionRule.IsVisible(isTopmost, overlapsCompactWindow, overlapsTargetProcess) && (!isTopmost || CanRaiseAboveWindow(windowAbove)))
				{
					return true;
				}
			}
			windowAbove = Win32NativeApi.GetWindow(windowAbove, 3u);
		}
		return false;
	}

	private static bool IsOverlappingProcessWindow(nint hwnd, NativeRect overlayBounds, int targetProcessId)
	{
		if (targetProcessId == 0 || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return false;
		}
		if (bounds.Right <= overlayBounds.Left || bounds.Left >= overlayBounds.Right || bounds.Bottom <= overlayBounds.Top || bounds.Top >= overlayBounds.Bottom)
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out var ownerProcessId);
		if (ownerProcessId != (uint)targetProcessId || ownerProcessId == (uint)Environment.ProcessId)
		{
			return false;
		}
		if (Win32NativeApi.DwmGetWindowAttribute(hwnd, 14u, out var cloaked, 4) == 0)
		{
			return cloaked == 0;
		}
		return true;
	}

	private static bool IsOverlappingCompactWindow(nint hwnd, NativeRect overlayBounds)
	{
		if (!Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return false;
		}
		if (bounds.Right <= overlayBounds.Left || bounds.Left >= overlayBounds.Right || bounds.Bottom <= overlayBounds.Top || bounds.Top >= overlayBounds.Bottom)
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out var ownerProcessId);
		if (ownerProcessId == (uint)Environment.ProcessId)
		{
			return false;
		}
		if (Win32NativeApi.DwmGetWindowAttribute(hwnd, 14u, out var cloaked, 4) == 0 && cloaked != 0)
		{
			return false;
		}
		string className = ReadWindowClass(hwnd);
		if (className is "tooltips_class32" or "#32768" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
		{
			return false;
		}
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromWindow(hwnd, 2u), ref monitorInfo))
		{
			return false;
		}
		if (TaskbarCompactRule.HasTaskbarProportions(bounds.Width, bounds.Height, monitorInfo.Bounds.Width, monitorInfo.Bounds.Height))
		{
			return !GameWindowDetector.IsTopmostScreenshotTool(hwnd);
		}
		return false;
	}

	public bool IsBackdropCaptureRestricted(NativeRect captureBounds)
	{
		nint windowBelow = Win32NativeApi.GetWindow(Handle, 2u);
		int overlappingWindowCount = 0;
		while (windowBelow != 0 && overlappingWindowCount < MaxVisibleWindowsToCheck)
		{
			if (Win32NativeApi.IsWindowVisible(windowBelow) && Win32NativeApi.GetWindowRect(windowBelow, out NativeRect bounds) && bounds.Right > captureBounds.Left && bounds.Left < captureBounds.Right && bounds.Bottom > captureBounds.Top && bounds.Top < captureBounds.Bottom)
			{
				overlappingWindowCount++;
				Win32NativeApi.GetWindowThreadProcessId(windowBelow, out var ownerProcessId);
				if (ownerProcessId != (uint)Environment.ProcessId && (Win32NativeApi.DwmGetWindowAttribute(windowBelow, 14u, out var cloaked, 4) != 0 || cloaked == 0) && !DwmWindowBounds.IsFullScreenLayeredOverlay(windowBelow))
				{
					int captureRestrictionFlag;
					if (Win32NativeApi.GetWindowDisplayAffinity(windowBelow, out uint displayAffinity))
					{
						captureRestrictionFlag = ((displayAffinity != 0) ? 1 : 0);
						if (captureRestrictionFlag != 0 && _loggedCaptureRestrictedWindows.Add(windowBelow))
						{
							PlatformLog.Log($"Glass: plain behind window 0x{windowBelow:X} ({ReadWindowClass(windowBelow)}, {TaskbarActivator.GetProcessName(windowBelow)}), which keeps itself out of captures");
						}
					}
					else
					{
						captureRestrictionFlag = 0;
					}
					return (byte)captureRestrictionFlag != 0;
				}
			}
			windowBelow = Win32NativeApi.GetWindow(windowBelow, 2u);
		}
		return false;
	}

	private static string ReadWindowClass(nint hwnd)
	{
		char[] classBuffer = new char[64];
		int length = Win32NativeApi.GetClassName(hwnd, classBuffer, classBuffer.Length);
		if (length <= 0)
		{
			return "";
		}
		return new string(classBuffer, 0, length);
	}

	private bool CanRaiseAboveWindow(nint hwnd)
	{
		long tickCount = Environment.TickCount64;
		if (!_raiseThrottles.TryGetValue(hwnd, out RaiseThrottle? state))
		{
			if (_raiseThrottles.Count >= MaxTrackedRaiseWindows)
				_raiseThrottles.Clear();
			_raiseThrottles[hwnd] = new RaiseThrottle { LastAttemptAt = tickCount, Attempts = 1 };
			return true;
		}
		if (tickCount < state.PausedUntil)
			return false;
		if (state.Attempts > 0 && tickCount - state.LastAttemptAt >= RaiseEpisodeResetMs)
			state.Attempts = 0;
		long delay = state.Attempts == 0
			? 0
			: Math.Min(RaiseBackoffLimitMs, (long)RaiseRetryDebounceMs << Math.Min(state.Attempts - 1, RaiseBackoffShiftLimit));
		if (tickCount - state.LastAttemptAt < delay)
			return false;
		state.LastAttemptAt = tickCount;
		state.Attempts++;
		if (state.Attempts >= RaiseMaxAttemptsPerEpisode)
		{
			state.Attempts = 0;
			state.PausedUntil = tickCount + RaiseEpisodePauseMs;
			state.Pauses++;
			if (state.Pauses == 1 || state.Pauses % 5 == 0)
				PlatformLog.Log("An always-on-top window (" + ReadWindowClass(hwnd) + ") keeps covering the island; pausing raises for " + RaiseEpisodePauseMs / 1000 + " s.");
		}
		return true;
	}

	public void SetVisible(bool visible)
	{
		Win32NativeApi.ShowWindow(Handle, visible ? 4 : 0);
		if (visible)
			KeepUnderlayBelow();
	}

	public void PostWakeMessage()
	{
		Win32NativeApi.PostMessage(Handle, 32769u, 0, 0);
	}

	public void SetClickThrough(bool clickThrough)
	{
		if (Handle != 0 && _clickThrough != clickThrough)
		{
			_clickThrough = clickThrough;
			nint extendedStyle = Win32NativeApi.GetWindowLongPtr(Handle, -20);
			nint updatedStyle = (clickThrough ? (extendedStyle | 0x20) : (extendedStyle & ~(nint)32));
			Win32NativeApi.SetWindowLongPtr(Handle, -20, updatedStyle);
		}
	}

	public bool IsClickThrough()
	{
		return _clickThrough;
	}

	public void EnableActivation()
	{
		SetActivationEnabled(true);
	}

	public void ActivateForInput()
	{
		if (Handle == 0)
		{
			return;
		}
		SetActivationEnabled(true);
		Win32NativeApi.ShowWindow(Handle, 5);
		Win32NativeApi.SetForegroundWindow(Handle);
		Win32NativeApi.SetFocus(Handle);
	}

	public void SetActivationEnabled(bool enabled)
	{
		if (Handle != 0 && enabled != _activationEnabled)
		{
			_activationEnabled = enabled;
			nint extendedStyle = Win32NativeApi.GetWindowLongPtr(Handle, -20);
			nint updatedStyle = (enabled ? (extendedStyle & ~(nint)134217728) : (extendedStyle | 0x8000000));
			Win32NativeApi.SetWindowLongPtr(Handle, -20, updatedStyle);
		}
	}

	public void CaptureMouse()
	{
		Win32NativeApi.SetCapture(Handle);
	}

	public static void ReleaseMouseCapture()
	{
		Win32NativeApi.ReleaseCapture();
	}

	private nint DispatchWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		try
		{
			return ProcessWindowMessage(hwnd, message, wParam, lParam);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"Island window message 0x{message:X4}: {exception}");
			if (message == 33)
			{
				return 3;
			}
			return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
		}
	}

	private nint ProcessWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		// Each client mouse message carries its own point, even if Windows coalesced the moves.
		if (message is 512u or 513u or 514u or 517u)
		{
			MousePosition = new PixelPoint
			{
				X = (short)(lParam & 0xFFFF),
				Y = (short)((lParam >> 16) & 0xFFFF)
			};
			IsLeftButtonDown = (wParam & LeftMouseButton) != 0;
		}
		switch (message)
		{
			case 256u:
				KeyDown?.Invoke((int)wParam, ((long)lParam & 0x40000000L) != 0);
				return 0;
			case 132u:
				{
					if (HitTest == null)
					{
						return 1;
					}
					PixelPoint hitPoint = new PixelPoint
					{
						X = (short)(lParam & 0xFFFF),
						Y = (short)((lParam >> 16) & 0xFFFF)
					};
					Win32NativeApi.ScreenToClient(hwnd, ref hitPoint);
					return HitTest(hitPoint.X, hitPoint.Y) ? 1 : (-1);
				}
			case 32u:
				{
					PixelPoint cursorPosition = MousePosition;
					Func<int, int, bool>? shouldShowHandCursor = ShouldShowHandCursor;
					Win32NativeApi.SetCursor((shouldShowHandCursor != null && shouldShowHandCursor(cursorPosition.X, cursorPosition.Y)) ? HandCursor : ArrowCursor);
					return 1;
				}
			case 512u:
				IsMouseOver = true;
				if (!_trackingMouseLeave)
				{
					_trackingMouseLeave = Win32NativeApi.TrackMouseLeave(hwnd);
					if (UseMouseWheelHook && _mouseWheelHook == null)
					{
						_mouseWheelHook = new MouseWheelHook(hwnd);
					}
				}
				MouseMoved?.Invoke();
				return 0;
			case 675u:
				_trackingMouseLeave = false;
				IsMouseOver = false;
				ReleaseMouseWheelHook();
				MouseLeft?.Invoke();
				return 0;
			case 533u:
				MouseCaptureLost?.Invoke();
				return 0;
			case 33u:
				if (KeepForegroundOnClick?.Invoke() == true)
					return 3; // MA_NOACTIVATE: deliver the click without stealing text input focus.
				MouseActivating?.Invoke(Win32NativeApi.GetForegroundWindow());
				return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
			case 513u:
				LeftButtonChanged?.Invoke(obj: true);
				return 0;
			case 514u:
				LeftButtonChanged?.Invoke(obj: false);
				return 0;
			case 517u:
				RightClicked?.Invoke();
				return 0;
			case 522u:
				MouseWheel?.Invoke((short)((wParam >> 16) & 0xFFFF));
				return 0;
			case 526u:
				HorizontalMouseWheel?.Invoke((short)((wParam >> 16) & 0xFFFF));
				return 0;
			case 32769u:
				WakeMessageReceived?.Invoke();
				return 0;
			case 32770u:
				TrayIconMessage?.Invoke((uint)(lParam & 0xFFFF));
				return 0;
			case 274u:
				if ((wParam & 0xFFF0) == MinimizeCommand)
				{
					return 0;
				}
				break;
			case 5u:
				if (wParam == SizeMinimized)
				{
					Win32NativeApi.ShowWindowAsync(hwnd, 4);
					return 0;
				}
				break;
			case 736u:
				Dpi = (uint)(wParam & 0xFFFF);
				DpiChanged?.Invoke(Dpi);
				return 0;
			case 126u:
				DisplayChanged?.Invoke();
				return 0;
			case 26u:
				if ((long)wParam == 20)
				{
					WallpaperChanged?.Invoke();
				}
				else if ((long)wParam == 47)
				{
					WorkAreaChanged?.Invoke();
				}
				break;
			case 536u:
				PowerBroadcast?.Invoke();
				return 1;
			case 17u:
				// Answer at once; Windows delivers the end notice and flags in WM_ENDSESSION.
				return 1;
			case 22u:
				if (wParam != 0)
				{
					SessionEndFlags = (uint)lParam;
					try
					{
						SessionEnded?.Invoke();
					}
					finally
					{
						if (QuitOnDestroy)
						{
							Win32NativeApi.PostQuitMessage(0);
						}
					}
				}
				else
				{
					SessionEndFlags = 0u;
					SessionEndCanceled?.Invoke();
				}
				return 0;
			case 16u:
				{
					Action? action = CloseRequested;
					if (action != null)
					{
						action();
					}
					else
					{
						Win32NativeApi.DestroyWindow(hwnd);
					}
					return 0;
				}
			case 786u:
				HotkeyPressed?.Invoke((int)wParam);
				return 0;
			case 797u:
				ClipboardUpdated?.Invoke();
				return 0;
			case 2u:
				ReleaseMouseWheelHook();
				Destroyed?.Invoke();
				if (QuitOnDestroy)
				{
					Win32NativeApi.PostQuitMessage(0);
				}
				return 0;
		}
		if (message == TrayIconReader.TaskbarCreatedMessage)
		{
			TaskbarCreated?.Invoke();
			return 0;
		}
		if (_appBarMessageId != 0 && message == _appBarMessageId)
		{
			AppBarMessage?.Invoke((int)wParam, lParam);
			return 0;
		}
		return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
	}

	public bool ProcessPendingMessages()
	{
		NativeMessage nativeMessage;
		while (Win32NativeApi.PeekMessage(out nativeMessage, 0, 0u, 0u, 1u))
		{
			if (nativeMessage.Message == 18)
			{
				return false;
			}
			Win32NativeApi.TranslateMessage(ref nativeMessage);
			Win32NativeApi.DispatchMessage(ref nativeMessage);
		}
		return true;
	}

	public static uint WaitForMessages(nint[] waitHandles, uint timeoutMs)
	{
		return Win32NativeApi.MsgWaitForMultipleObjectsEx((uint)waitHandles.Length, waitHandles, timeoutMs, 1279u, 0u);
	}

	public static uint WaitForAnimation(double delayMs)
	{
		if (delayMs <= 0.5)
		{
			return WaitForMessages(Array.Empty<nint>(), 0u);
		}
		var handles = _animationWaitHandles ??= [Win32NativeApi.CreateWaitableTimerEx(0, 0, 2u, 2031619u)];
		uint timeoutMs = (uint)Math.Ceiling(delayMs);
		if (handles[0] == 0)
		{
			return WaitForMessages(Array.Empty<nint>(), timeoutMs);
		}
		long relativeDueTime = -(long)(delayMs * 10000.0);
		if (!Win32NativeApi.SetWaitableTimer(handles[0], ref relativeDueTime, 0, 0, 0, false))
		{
			return WaitForMessages(Array.Empty<nint>(), timeoutMs);
		}
		return WaitForMessages(handles, timeoutMs + 50);
	}

	private void ReleaseMouseWheelHook()
	{
		_mouseWheelHook?.Dispose();
		_mouseWheelHook = null;
	}

	public void Dispose()
	{
		_underlayWindow = 0;
		SetGlobalMouseInput(false);
		if (Handle != 0)
		{
			nint hwnd = Handle;
			Win32NativeApi.DestroyWindow(hwnd);
			if (WindowsByHandle.TryGetValue(hwnd, out OverlayWindow? window) && window == this)
			{
				WindowsByHandle.Remove(hwnd);
			}
			Handle = (nint)0;
		}
	}

}
