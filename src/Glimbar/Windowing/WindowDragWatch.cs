using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Glimbar.Windowing;

// A held pointer over the island means one of two things: files dragged onto it, or a window dragged past it.
// A window drag either runs the system move loop or keeps moving the foreground window; a file drag does neither.
internal sealed class WindowDragWatch
{
	private const uint InMoveSize = 2u;
	private const uint MoveSizeStartEvent = 0x000A;
	private const uint MoveSizeEndEvent = 0x000B;
	private const uint OutOfContext = 0u;
	private const uint SkipOwnProcess = 2u;
	private const int WindowCountLimit = 64;
	private const long SampleIntervalMilliseconds = 50;
	private const long MoveSizeFallbackIntervalMilliseconds = 200;
	private const long MoveSizeValidationIntervalMilliseconds = 250;
	private const int MoveThresholdPixels = 2;

	private readonly Func<bool> _inMoveSizeLoop;
	private readonly Func<(nint Window, NativeRect Rect)> _readForeground;
	private readonly Win32NativeApi.WinEventProc _moveSizeCallback;
	private readonly nint _moveSizeHook;
	private int _moveSizeActive;
	private long _lastMoveSizeFallbackAt;
	private long _lastMoveSizeValidationAt;
	private nint _trackedWindow;
	private NativeRect _trackedRect;
	private long? _lastSampleAt;
	private bool _movedDuringPress;

	internal WindowDragWatch()
	{
		_inMoveSizeLoop = IsAnyWindowInMoveSizeLoop;
		_readForeground = ReadForegroundWindow;
		_moveSizeCallback = OnMoveSizeEvent;
		_moveSizeHook = Win32NativeApi.SetWinEventHook(MoveSizeStartEvent, MoveSizeEndEvent, 0,
			_moveSizeCallback, 0u, 0u, OutOfContext | SkipOwnProcess);
	}

	// Call on every pointer update: a released button starts the next press from scratch.
	public bool IsWindowBeingDragged(bool leftDown, long nowMilliseconds)
	{
		if (!leftDown)
		{
			Volatile.Write(ref _moveSizeActive, 0);
			Volatile.Write(ref _lastMoveSizeFallbackAt, long.MinValue / 2);
			_trackedWindow = 0;
			_movedDuringPress = false;
			_lastSampleAt = null;
			return false;
		}
		if (_inMoveSizeLoop())
		{
			return true;
		}
		if (_lastSampleAt is long lastSample && nowMilliseconds - lastSample < SampleIntervalMilliseconds)
		{
			return _movedDuringPress;
		}
		_lastSampleAt = nowMilliseconds;
		var (window, rect) = _readForeground();
		if (window != 0 && window == _trackedWindow && HasMoved(_trackedRect, rect))
		{
			_movedDuringPress = true;
		}
		_trackedWindow = window;
		_trackedRect = rect;
		return _movedDuringPress;
	}

	internal static bool HasMoved(NativeRect previous, NativeRect current) =>
		Math.Abs(current.Left - previous.Left) >= MoveThresholdPixels
		|| Math.Abs(current.Top - previous.Top) >= MoveThresholdPixels
		|| Math.Abs(current.Right - previous.Right) >= MoveThresholdPixels
		|| Math.Abs(current.Bottom - previous.Bottom) >= MoveThresholdPixels;

	private static (nint Window, NativeRect Rect) ReadForegroundWindow()
	{
		nint window = Win32NativeApi.GetForegroundWindow();
		Win32NativeApi.GetWindowRect(window, out NativeRect rect);
		return (window, rect);
	}

	private void OnMoveSizeEvent(nint hook, uint eventType, nint window, int objectId, int childId,
		uint threadId, uint eventTime)
	{
		if (eventType == MoveSizeStartEvent)
		{
			Volatile.Write(ref _lastMoveSizeValidationAt, Environment.TickCount64);
			Volatile.Write(ref _moveSizeActive, 1);
		}
		else
		{
			Volatile.Write(ref _moveSizeActive, 0);
		}
	}

	private bool IsAnyWindowInMoveSizeLoop()
	{
		long now = Environment.TickCount64;
		if (Volatile.Read(ref _moveSizeActive) != 0)
		{
			if (_moveSizeHook == 0 || now - Volatile.Read(ref _lastMoveSizeValidationAt) < MoveSizeValidationIntervalMilliseconds)
				return true;
			Volatile.Write(ref _lastMoveSizeValidationAt, now);
			bool moving = ScanThreadsInMoveSizeLoop();
			if (!moving)
				Volatile.Write(ref _moveSizeActive, 0);
			return moving;
		}
		if (_moveSizeHook != 0 && now - Volatile.Read(ref _lastMoveSizeFallbackAt) < MoveSizeFallbackIntervalMilliseconds)
			return false;
		Volatile.Write(ref _lastMoveSizeFallbackAt, now);
		bool fallbackMoving = ScanThreadsInMoveSizeLoop();
		if (_moveSizeHook != 0)
		{
			Volatile.Write(ref _moveSizeActive, fallbackMoving ? 1 : 0);
			if (fallbackMoving)
				Volatile.Write(ref _lastMoveSizeValidationAt, now);
		}
		return fallbackMoving;
	}

	private static bool ScanThreadsInMoveSizeLoop()
	{
		if (IsThreadInMoveSizeLoop(Win32NativeApi.GetForegroundWindow()))
		{
			return true;
		}
		int scanned = 0;
		bool moving = false;
		Win32NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (!Win32NativeApi.IsWindowVisible(window))
			{
				return true;
			}
			if (++scanned > WindowCountLimit)
			{
				return false;
			}
			if (!IsThreadInMoveSizeLoop(window))
			{
				return true;
			}
			moving = true;
			return false;
		}, 0);
		return moving;
	}

	private static bool IsThreadInMoveSizeLoop(nint window)
	{
		uint threadId = Win32NativeApi.GetWindowThreadProcessId(window, out _);
		if (threadId == 0)
		{
			return false;
		}
		var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
		return GetGUIThreadInfo(threadId, ref info) && (info.Flags & InMoveSize) != 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct GuiThreadInfo
	{
		public uint Size;
		public uint Flags;
		public nint ActiveWindow;
		public nint FocusWindow;
		public nint CaptureWindow;
		public nint MenuOwnerWindow;
		public nint MoveSizeWindow;
		public nint CaretWindow;
		public int CaretLeft;
		public int CaretTop;
		public int CaretRight;
		public int CaretBottom;
	}

	[DllImport("user32.dll", EntryPoint = "GetGUIThreadInfo")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
}
