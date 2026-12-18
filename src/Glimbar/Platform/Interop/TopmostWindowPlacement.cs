using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal static class TopmostWindowPlacement
{
	private const int PollIntervalMs = 200;

	private const int WatchDurationMs = 2000;

	private static long _watchUntilTicks;

	private const int MaxWindowsToCheck = 4096;

	private static readonly nint HwndBottom = 1;

	private static HwndSource? _desktopProbe;

	private static nint _foregroundHook;

	private static readonly Win32NativeApi.WinEventProc ForegroundChanged = delegate
	{
		_watchUntilTicks = Environment.TickCount64 + WatchDurationMs;
		PollShowDesktop();
		_pollTimer?.Start();
	};

	private static DispatcherTimer? _pollTimer;

	[ThreadStatic]
	private static char[]? _classNameBuffer;

	public static bool IsShowDesktopActive { get; private set; }

	public static event Action? ShowDesktopTick;

	private const uint TopmostStyle = 8u;

	private static readonly nint HwndTopmost = -1;

	private static readonly nint HwndNotTopmost = -2;

	public static event Action<bool>? ShowDesktopChanged;

	public static string PlaceAboveDesktop(nint hwnd)
	{
		nint desktop = FindDesktopWindow();
		nint insertAfter = HwndTopmost;
		uint processId = (uint)Environment.ProcessId;
		for (nint candidate = ((desktop == 0) ? 0 : Win32NativeApi.GetWindow(desktop, 3u)); candidate != 0; candidate = Win32NativeApi.GetWindow(candidate, 3u))
		{
			if (candidate != hwnd && Win32NativeApi.IsWindowVisible(candidate) && ((int)Win32NativeApi.GetWindowLongPtr(candidate, -20) & TopmostStyle) != 0 && Win32NativeApi.GetWindowThreadProcessId(candidate, out var ownerId) != 0 && ownerId == processId)
			{
				insertAfter = candidate;
				break;
			}
		}
		bool moved = SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, 19u);
		int firstError = ((!moved) ? Marshal.GetLastPInvokeError() : 0);
		if (!moved && insertAfter != HwndTopmost)
		{
			insertAfter = HwndTopmost;
			moved = SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, 19u);
		}
		string placement = insertAfter == HwndTopmost ? "at the top of the always-on-top windows" : $"under Glimbar's 0x{insertAfter:X}";
		string status = moved ? "moved" : $"refused ({Marshal.GetLastPInvokeError()})";
		string firstFailure = firstError == 0 ? "" : $" (first place refused: {firstError})";
		return $"desktop 0x{desktop:X}, put {placement}, {status}{firstFailure}, over the desktop now: {IsAboveDesktop(hwnd)}";
	}

	public static bool IsAboveDesktop(nint hwnd)
	{
		nint desktop = FindDesktopWindow();
		if (desktop != 0)
		{
			return IsAboveWindow(hwnd, desktop);
		}
		return false;
	}

	public static bool IsDesktopAboveWindow(nint hwnd)
	{
		nint desktop = GetVisibleDesktopWindow();
		if (desktop != 0 && hwnd != 0)
		{
			return IsAboveWindow(desktop, hwnd);
		}
		return false;
	}

	public static bool HasNonDesktopWindowBelowDesktop()
	{
		nint desktop = GetVisibleDesktopWindow();
		nint windowBelow = desktop != 0 ? Win32NativeApi.GetWindow(desktop, 2u) : 0;
		while (windowBelow != 0 && IsDesktopClass(windowBelow))
		{
			windowBelow = Win32NativeApi.GetWindow(windowBelow, 2u);
		}
		return windowBelow != 0;
	}

	private static ReadOnlySpan<char> ReadWindowClass(nint hwnd)
	{
		char[] buffer = _classNameBuffer ??= new char[32];
		int length = Win32NativeApi.GetClassName(hwnd, buffer, buffer.Length);
		return buffer.AsSpan(0, Math.Clamp(length, 0, buffer.Length));
	}

	private static bool IsDesktopClass(nint hwnd)
	{
		ReadOnlySpan<char> windowClass = ReadWindowClass(hwnd);
		return windowClass.SequenceEqual("Progman") || windowClass.SequenceEqual("WorkerW");
	}

	public static nint GetVisibleDesktopWindow()
	{
		nint desktop = FindDesktopWindow();
		if (desktop == 0 || !Win32NativeApi.IsWindowVisible(desktop))
		{
			return 0;
		}
		return desktop;
	}

	public static void MoveToBottom(nint hwnd)
	{
		if (((int)Win32NativeApi.GetWindowLongPtr(hwnd, -20) & TopmostStyle) != 0)
		{
			Win32NativeApi.SetWindowPos(hwnd, HwndNotTopmost, 0, 0, 0, 0, 19u);
		}
		Win32NativeApi.SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, 19u);
	}

	[DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
	private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

	public static void StartShowDesktopWatch()
	{
		if (_desktopProbe == null)
		{
			HwndSourceParameters parameters = new HwndSourceParameters("Glimbar show desktop probe");
			parameters.WindowStyle = int.MinValue;
			parameters.ExtendedWindowStyle = 134217856;
			parameters.Width = 1;
			parameters.Height = 1;
			parameters.PositionX = -32000;
			parameters.PositionY = -32000;
			_desktopProbe = new HwndSource(parameters);
			MoveProbeToBottom();
			_pollTimer = new DispatcherTimer(DispatcherPriority.Background)
			{
				Interval = TimeSpan.FromMilliseconds(PollIntervalMs)
			};
			_pollTimer.Tick += delegate
			{
				PollShowDesktop();
			};
			_foregroundHook = Win32NativeApi.SetWinEventHook(3u, 3u, 0, ForegroundChanged, 0u, 0u, 0u);
			if (IsDesktopForeground())
			{
				_pollTimer.Start();
			}
			AppLogger.Log("Show desktop watch: on (focus hook " + ((_foregroundHook != 0) ? "set" : "refused") + ")");
		}
	}

	public static void StopShowDesktopWatch()
	{
		if (_foregroundHook != 0)
		{
			Win32NativeApi.UnhookWinEvent(_foregroundHook);
		}
		_foregroundHook = 0;
		_pollTimer?.Stop();
		_pollTimer = null;
		_desktopProbe?.Dispose();
		_desktopProbe = null;
		if (IsShowDesktopActive)
		{
			IsShowDesktopActive = false;
			ShowDesktopChanged?.Invoke(obj: false);
		}
	}

	private static void PollShowDesktop()
	{
		if (_desktopProbe == null)
		{
			return;
		}
		nint desktop = FindDesktopWindow();
		bool showDesktopActive = desktop != 0 && Win32NativeApi.IsWindowVisible(desktop) && IsAboveWindow(desktop, _desktopProbe.Handle);
		if (!showDesktopActive)
		{
			MoveProbeToBottom();
			if (Environment.TickCount64 > _watchUntilTicks && !IsDesktopForeground())
			{
				_pollTimer?.Stop();
			}
		}
		if (showDesktopActive && IsShowDesktopActive)
		{
			ShowDesktopTick?.Invoke();
		}
		if (showDesktopActive != IsShowDesktopActive)
		{
			IsShowDesktopActive = showDesktopActive;
			AppLogger.Log(showDesktopActive ? "Show desktop is on: the desktop widgets come in front of the desktop" : "Show desktop is off: the desktop widgets go back under the windows");
			ShowDesktopChanged?.Invoke(showDesktopActive);
		}
	}

	private static void MoveProbeToBottom()
	{
		HwndSource? probe = _desktopProbe;
		if (probe != null && Win32NativeApi.GetWindow(probe.Handle, 2u) != 0)
		{
			Win32NativeApi.SetWindowPos(probe.Handle, HwndBottom, 0, 0, 0, 0, 19u);
		}
	}

	private static nint FindDesktopWindow()
	{
		nint programManager = Win32NativeApi.FindWindowEx(0, 0, "Progman", null);
		if (programManager != 0 && Win32NativeApi.FindWindowEx(programManager, 0, "SHELLDLL_DefView", null) != 0)
		{
			return programManager;
		}
		for (nint workerWindow = Win32NativeApi.FindWindowEx(0, 0, "WorkerW", null); workerWindow != 0; workerWindow = Win32NativeApi.FindWindowEx(0, workerWindow, "WorkerW", null))
		{
			if (Win32NativeApi.IsWindowVisible(workerWindow) && Win32NativeApi.FindWindowEx(workerWindow, 0, "SHELLDLL_DefView", null) != 0)
			{
				return workerWindow;
			}
		}
		return 0;
	}

	private static bool IsAboveWindow(nint hwnd, nint otherHwnd)
	{
		nint windowBelow = Win32NativeApi.GetWindow(hwnd, 2u);
		int checkedCount = 0;
		while (windowBelow != 0 && checkedCount < MaxWindowsToCheck)
		{
			if (windowBelow == otherHwnd)
			{
				return true;
			}
			windowBelow = Win32NativeApi.GetWindow(windowBelow, 2u);
			checkedCount++;
		}
		return false;
	}

	private static bool IsDesktopForeground()
	{
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		if (foregroundWindow == 0)
		{
			return false;
		}
		return IsDesktopClass(foregroundWindow);
	}
}
