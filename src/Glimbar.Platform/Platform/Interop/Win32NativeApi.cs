using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed class PdhCounterBuffer : IDisposable
{
	public nint Buffer { get; private set; }
	private uint _capacity;

	public void Ensure(uint bytes)
	{
		if (bytes == 0 || bytes <= _capacity)
			return;
		Buffer = Marshal.ReAllocHGlobal(Buffer, (nint)bytes);
		_capacity = bytes;
	}

	public void Dispose()
	{
		if (Buffer != 0)
			Marshal.FreeHGlobal(Buffer);
		Buffer = 0;
		_capacity = 0;
	}
}

internal static class Win32NativeApi
{
	public struct CursorInfo
	{
		public uint Size;
		public uint Flags;
		public nint Cursor;
		public PixelPoint ScreenPosition;
	}

	public delegate bool MonitorEnumProc(nint monitor, nint deviceContext, ref NativeRect bounds, nint data);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	public struct NotifyIconData
	{
		public uint Size;
		public nint Window;
		public uint Id;
		public uint Flags;
		public uint CallbackMessage;
		public nint Icon;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Tooltip;
		public uint State;
		public uint StateMask;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
		public string BalloonText;
		public uint TimeoutOrVersion;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
		public string BalloonTitle;
		public uint InfoFlags;
		public Guid IconGuid;
		public nint BalloonIcon;
	}

	public struct IconInfo
	{
		public IconInfo() { }

		public bool IsIcon = default;
		public uint HotspotX = default;
		public uint HotspotY = default;
		public nint MaskBitmap = default;
		public nint ColorBitmap = default;
	}

	public struct BitmapInfoHeader
	{
		public uint Size;
		public int Width;
		public int Height;
		public ushort Planes;
		public ushort BitCount;
		public uint Compression;
		public uint ImageSize;
		public int XPixelsPerMeter;
		public int YPixelsPerMeter;
		public uint ColorsUsed;
		public uint ColorsImportant;
	}

	public delegate void WinEventProc(nint hook, uint eventType, nint window, int objectId, int childId, uint eventThreadId, uint eventTime);

	public delegate bool EnumWindowsProc(nint window, nint data);

	public static readonly nint TopmostWindow = -1;

	public static readonly nint PerMonitorV2DpiAwarenessContext = -4;

	private static nint _largeIconHandle;

	private static nint _smallIconHandle;

	private const int CurrentDisplaySettings = -1;

	internal const uint MonitorDefaultToNearest = 2;
	private const uint CursorShowing = 1;
	private const uint PrimaryMonitor = 1;
	private const uint SetIconMessage = 0x0080;
	private const uint PdhFormatDouble = 0x200;
	private const uint PdhMoreData = 0x800007D2;
	private const uint PdhNewData = 1;

	[DllImport("user32.dll", EntryPoint = "GetMessageTime")]
	public static extern int GetMessageTime();

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassExW", SetLastError = true)]
	public static extern ushort RegisterClassEx(ref WindowClassEx windowClass);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW", SetLastError = true)]
	public static extern nint CreateWindowEx(uint exStyle, [MarshalAs(UnmanagedType.LPWStr)] string className, [MarshalAs(UnmanagedType.LPWStr)] string? lpWindowName, uint style, int x, int y, int width, int height, nint parentHandle, nint menuHandle, nint instanceHandle, nint createParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "DefWindowProcW")]
	public static extern nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "DestroyWindow")]
	public static extern bool DestroyWindow(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "ShowWindow")]
	public static extern bool ShowWindow(nint hWnd, int cmdShow);

	[DllImport("user32.dll", EntryPoint = "SetWindowPos")]
	public static extern bool SetWindowPos(nint hWnd, nint insertAfter, int x, int y, int width, int height, uint flags);

	[DllImport("user32.dll", EntryPoint = "SetLayeredWindowAttributes")]
	public static extern bool SetLayeredWindowAttributes(nint hWnd, uint colorKey, byte alpha, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PeekMessageW")]
	public static extern bool PeekMessage(out NativeMessage msg, nint hWnd, uint msgFilterMin, uint msgFilterMax, uint removeMsg);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	public static extern bool TranslateMessage(ref NativeMessage msg);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "DispatchMessageW")]
	public static extern nint DispatchMessage(ref NativeMessage msg);

	[DllImport("user32.dll", EntryPoint = "PostQuitMessage")]
	public static extern void PostQuitMessage(int exitCode);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PostMessageW")]
	public static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
	public static extern uint WaitForSingleObject(nint handle, uint timeoutMilliseconds);

	[DllImport("user32.dll", EntryPoint = "GetCursorPos")]
	public static extern bool GetCursorPos(out PixelPoint cursorPosition);

	[DllImport("user32.dll", EntryPoint = "GetClipCursor")]
	public static extern bool GetClipCursor(out NativeRect rect);

	[DllImport("user32.dll", EntryPoint = "GetCursorInfo", SetLastError = true)]
	public static extern bool GetCursorInfo(ref CursorInfo cursorInfo);

	public static bool IsCursorVisible()
	{
		var cursor = new CursorInfo { Size = (uint)Marshal.SizeOf<CursorInfo>() };
		return !GetCursorInfo(ref cursor) || ((cursor.Flags & CursorShowing) != 0 && cursor.Cursor != 0);
	}

	public static bool TryGetCursor(out PixelPoint position, out bool visible)
	{
		var cursor = new CursorInfo { Size = (uint)Marshal.SizeOf<CursorInfo>() };
		if (GetCursorInfo(ref cursor))
		{
			position = cursor.ScreenPosition;
			visible = (cursor.Flags & CursorShowing) != 0 && cursor.Cursor != 0;
			return true;
		}
		visible = true;
		return GetCursorPos(out position);
	}

	[DllImport("user32.dll", EntryPoint = "LoadCursorW", SetLastError = true)]
	public static extern nint LoadCursor(nint instanceHandle, nint cursorName);

	[DllImport("user32.dll", EntryPoint = "SetCursor")]
	public static extern nint SetCursor(nint cursorHandle);

	[DllImport("user32.dll", EntryPoint = "ValidateRect")]
	public static extern bool ValidateRect(nint hWnd, nint rect);

	[DllImport("user32.dll", EntryPoint = "SetFocus")]
	public static extern nint SetFocus(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "GetFocus")]
	public static extern nint GetFocus();

	[DllImport("user32.dll", EntryPoint = "SetWindowDisplayAffinity", SetLastError = true)]
	public static extern bool SetWindowDisplayAffinity(nint windowHandle, uint displayAffinity);

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	public static extern bool ShowWindowAsync(nint hWnd, int cmdShow);

	[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
	public static extern short GetAsyncKeyState(int virtualKey);

	[DllImport("user32.dll", EntryPoint = "GetKeyState")]
	public static extern short GetKeyState(int virtualKey);

	[DllImport("user32.dll", EntryPoint = "GetKeyboardState")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GetKeyboardState(byte[] keyState);

	[DllImport("user32.dll", EntryPoint = "ScreenToClient")]
	public static extern bool ScreenToClient(nint hWnd, ref PixelPoint point);

	[StructLayout(LayoutKind.Sequential)]
	internal struct MouseTrackingRequest
	{
		public uint Size;
		public uint Flags;
		public nint Window;
		public uint HoverTime;
	}

	[DllImport("user32.dll", EntryPoint = "TrackMouseEvent")]
	private static extern bool TrackMouseEvent(ref MouseTrackingRequest track);

	public static bool TrackMouseLeave(nint window)
	{
		const uint leave = 0x00000002;
		var request = new MouseTrackingRequest
		{
			Size = (uint)Marshal.SizeOf<MouseTrackingRequest>(),
			Flags = leave,
			Window = window
		};
		return TrackMouseEvent(ref request);
	}

	[DllImport("user32.dll", EntryPoint = "MonitorFromPoint")]
	public static extern nint MonitorFromPoint(PixelPoint point, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
	public static extern bool GetMonitorInfo(nint monitorHandle, ref MonitorInfo monitorInfo);

	[DllImport("user32.dll", EntryPoint = "EnumDisplayMonitors")]
	public static extern bool EnumDisplayMonitors(nint hdc, nint clipRect, MonitorEnumProc enumProc, nint data);

	[DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")]
	public static extern bool SetProcessDpiAwarenessContext(nint dpiAwarenessContext);

	[DllImport("user32.dll", EntryPoint = "WindowFromPoint")]
	public static extern nint WindowFromPoint(PixelPoint point);

	[DllImport("user32.dll", EntryPoint = "GetAncestor")]
	public static extern nint GetAncestor(nint hWnd, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetDpiForWindow")]
	public static extern uint GetDpiForWindow(nint hWnd);

	[DllImport("shcore.dll", EntryPoint = "GetDpiForMonitor")]
	public static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
	public static extern nint GetWindowLongPtr(nint hWnd, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
	public static extern nint SetWindowLongPtr(nint hWnd, int index, nint newValue);

	[DllImport("user32.dll", EntryPoint = "SetCapture")]
	public static extern nint SetCapture(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "ReleaseCapture")]
	public static extern bool ReleaseCapture();

	[DllImport("user32.dll", EntryPoint = "MsgWaitForMultipleObjectsEx")]
	public static extern uint MsgWaitForMultipleObjectsEx(uint count, nint[] handles, uint milliseconds, uint wakeMask, uint flags);

	[DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", SetLastError = true)]
	public static extern nint CreateWaitableTimerEx(nint timerAttributes, nint timerName, uint flags, uint desiredAccess);

	[DllImport("kernel32.dll", EntryPoint = "SetWaitableTimer", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool SetWaitableTimer(nint timerHandle, ref long dueTime, int period, nint completionRoutine, nint completionArg, [MarshalAs(UnmanagedType.Bool)] bool resume);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW", SetLastError = true)]
	public static extern nint GetModuleHandle(string? moduleName);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	public static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	public static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
	public static extern bool QueryFullProcessImageName(nint processHandle, uint flags, [Out] char[] exeName, ref uint size);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
	public static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll", EntryPoint = "TerminateProcess")]
	public static extern bool TerminateProcess(nint processHandle, uint exitCode);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "RegisterApplicationRestart")]
	public static extern int RegisterApplicationRestart(string commandLine, uint flags);

	[DllImport("psapi.dll", EntryPoint = "EmptyWorkingSet")]
	public static extern bool EmptyWorkingSet(nint processHandle);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
	public static extern int MessageBox(nint hWnd, [MarshalAs(UnmanagedType.LPWStr)] string text, [MarshalAs(UnmanagedType.LPWStr)] string caption, uint type);

	[DllImport("dcomp.dll", EntryPoint = "DCompositionCreateDevice2", ExactSpelling = true)]
	public static extern int DCompositionCreateDevice2(nint renderingDevice, in Guid iid, out nint compositionDevice);

	[DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
	public static extern int DwmSetWindowAttribute(nint hWnd, uint attribute, ref int value, int size);

	public static List<MonitorInfo> EnumerateMonitors()
	{
		var monitors = new List<MonitorInfo>();
		EnumDisplayMonitors(0, 0, AddMonitor, 0);
		monitors.Sort(static (left, right) => left.Bounds.Left.CompareTo(right.Bounds.Left));
		return monitors;

		bool AddMonitor(nint monitor, nint deviceContext, ref NativeRect bounds, nint data)
		{
			var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
			if (GetMonitorInfo(monitor, ref info))
			{
				monitors.Add(info);
			}
			return true;
		}
	}

	public static nint MonitorFromInfo(in MonitorInfo info)
	{
		var center = new PixelPoint
		{
			X = info.Bounds.Left + info.Bounds.Width / 2,
			Y = info.Bounds.Top + info.Bounds.Height / 2
		};
		return MonitorFromPoint(center, MonitorDefaultToNearest);
	}

	public static uint GetMonitorDpi(in MonitorInfo info, uint fallbackDpi = 96u)
	{
		nint monitor = MonitorFromInfo(in info);
		return monitor != 0 && GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi != 0
			? dpi : fallbackDpi;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
	public static extern nint FindWindowEx(nint parentHandle, nint childAfter, string? className, string? windowName);

	[DllImport("user32.dll", EntryPoint = "SendMessageW")]
	public static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
	public static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
	public static extern uint RegisterWindowMessage(string name);

	[DllImport("user32.dll", EntryPoint = "CreatePopupMenu")]
	public static extern nint CreatePopupMenu();

	[DllImport("user32.dll", EntryPoint = "DestroyMenu")]
	public static extern bool DestroyMenu(nint menuHandle);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
	public static extern bool AppendMenu(nint menuHandle, uint flags, nuint itemId, [MarshalAs(UnmanagedType.LPWStr)] string? itemText);

	[DllImport("user32.dll", EntryPoint = "TrackPopupMenu")]
	public static extern int TrackPopupMenu(nint menuHandle, uint flags, int x, int y, int reserved, nint hWnd, nint rect);

	[DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
	public static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "CreateIconIndirect")]
	public static extern nint CreateIconIndirect(ref IconInfo iconInfo);

	[DllImport("user32.dll", EntryPoint = "DestroyIcon")]
	public static extern bool DestroyIcon(nint iconHandle);

	[DllImport("user32.dll", EntryPoint = "CopyIcon")]
	public static extern nint CopyIcon(nint iconHandle);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
	public static extern uint ExtractIconEx(string filePath, int iconIndex, out nint largeIcon, out nint smallIcon, uint iconCount);

	public static void ApplyProcessIcons(nint hWnd)
	{
		if (hWnd == 0)
		{
			return;
		}
		try
		{
			if (_largeIconHandle == 0 && _smallIconHandle == 0)
			{
				string? processPath = Environment.ProcessPath;
				if (processPath == null || ExtractIconEx(processPath, 0, out _largeIconHandle, out _smallIconHandle, 1u) == 0)
				{
					return;
				}
			}
			if (_largeIconHandle != 0)
			{
				SendMessage(hWnd, SetIconMessage, 1, _largeIconHandle);
			}
			if (_smallIconHandle != 0)
			{
				SendMessage(hWnd, SetIconMessage, 0, _smallIconHandle);
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Window icon: " + exception.Message);
		}
	}

	[DllImport("gdi32.dll", EntryPoint = "CreateDIBSection")]
	public static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader bitmapInfo, uint usage, out nint bits, nint sectionHandle, uint offset);

	[DllImport("gdi32.dll", EntryPoint = "CreateBitmap")]
	public static extern nint CreateBitmap(int width, int height, uint planes, uint bitCount, nint bits);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	public static extern bool DeleteObject(nint gdiObject);

	[DllImport("user32.dll", EntryPoint = "SetWinEventHook")]
	public static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint eventModule, WinEventProc eventProc, uint processId, uint threadId, uint flags);

	[DllImport("user32.dll", EntryPoint = "UnhookWinEvent")]
	public static extern bool UnhookWinEvent(nint hookHandle);

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	public static extern bool EnumWindows(EnumWindowsProc enumProc, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
	public static extern nint GetForegroundWindow();

	[DllImport("user32.dll", EntryPoint = "GetWindowRect")]
	public static extern bool GetWindowRect(nint hWnd, out NativeRect rect);

	[DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
	public static extern int GetSystemMetrics(int index);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	public static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "GetWindowDisplayAffinity")]
	public static extern bool GetWindowDisplayAffinity(nint windowHandle, out uint processId);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	public static extern nint GetWindow(nint hWnd, uint cmd);

	[DllImport("user32.dll", EntryPoint = "IsIconic")]
	public static extern bool IsIconic(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "IsZoomed")]
	public static extern bool IsZoomed(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	public static extern int GetClassName(nint hWnd, [Out] char[] className, int maxCount);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	public static extern uint GetWindowThreadProcessId(nint windowHandle, out uint processId);

	[DllImport("user32.dll", EntryPoint = "MonitorFromWindow")]
	public static extern nint MonitorFromWindow(nint hWnd, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
	private static extern bool GetMonitorInfoEx(nint monitorHandle, ref MonitorInfoEx monitorInfo);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
	private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

	private static bool TryGetMonitorInfo(nint handle, out MonitorInfoEx info)
	{
		info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
		return handle != 0 && GetMonitorInfoEx(handle, ref info);
	}

	public static (string Device, NativeRect Bounds)? GetMonitorAtPoint(int x, int y)
	{
		nint monitor = MonitorFromPoint(new PixelPoint { X = x, Y = y }, MonitorDefaultToNearest);
		return TryGetMonitorInfo(monitor, out var info) ? (info.DeviceName, info.Bounds) : null;
	}

	public static string GetMonitorDeviceName(in MonitorInfo monitor) => GetDeviceName(MonitorFromInfo(in monitor));

	public static string GetDeviceName(nint monitorHandle) =>
		TryGetMonitorInfo(monitorHandle, out var info) ? info.DeviceName ?? string.Empty : string.Empty;

	public static int FindMonitorIndex(List<MonitorInfo> monitors, string? device)
	{
		if (!string.IsNullOrEmpty(device))
		{
			for (int index = 0; index < monitors.Count; index++)
			{
				if (string.Equals(GetMonitorDeviceName(monitors[index]), device, StringComparison.OrdinalIgnoreCase))
				{
					return index;
				}
			}
		}
		return Math.Max(0, monitors.FindIndex(static monitor => (monitor.Flags & PrimaryMonitor) != 0));
	}

	public static double GetWindowRefreshRate(nint hWnd)
	{
		try
		{
			nint monitor = MonitorFromWindow(hWnd, MonitorDefaultToNearest);
			// A null device selects the primary display when the window has no monitor.
			string? device = TryGetMonitorInfo(monitor, out var info) ? info.DeviceName : null;
			var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
			if (EnumDisplaySettings(device, CurrentDisplaySettings, ref mode) && mode.DisplayFrequency > 1)
			{
				return mode.DisplayFrequency;
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Refresh rate: " + exception.Message);
		}
		return 60.0;
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	public static extern int DwmGetWindowAttribute(nint hWnd, uint attribute, out int value, int size);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	public static extern int DwmGetWindowAttributeRect(nint hWnd, uint attribute, out NativeRect value, int size);

	[DllImport("shell32.dll", EntryPoint = "SHQueryUserNotificationState")]
	public static extern int SHQueryUserNotificationState(out int notificationState);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "DragQueryFileW")]
	public static extern uint DragQueryFile(nint dropHandle, uint fileIndex, char[]? fileName, uint fileNameSize);

	[DllImport("user32.dll", EntryPoint = "OpenClipboard", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool OpenClipboard(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "CloseClipboard")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool CloseClipboard();

	[DllImport("user32.dll", EntryPoint = "GetClipboardData")]
	public static extern nint GetClipboardData(uint format);

	[DllImport("kernel32.dll", EntryPoint = "GlobalLock")]
	public static extern nint GlobalLock(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GlobalUnlock")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GlobalUnlock(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GlobalSize")]
	public static extern nuint GlobalSize(nint handle);

	[DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
	public static extern bool RegisterHotKey(nint windowHandle, int hotkeyId, uint modifiers, uint virtualKey);

	[DllImport("user32.dll", EntryPoint = "UnregisterHotKey")]
	public static extern bool UnregisterHotKey(nint hWnd, int hotkeyId);

	[DllImport("user32.dll", EntryPoint = "AddClipboardFormatListener", SetLastError = true)]
	public static extern bool AddClipboardFormatListener(nint hWnd);

	[DllImport("user32.dll", EntryPoint = "RemoveClipboardFormatListener")]
	public static extern bool RemoveClipboardFormatListener(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClipboardFormatW")]
	public static extern uint RegisterClipboardFormat(string formatName);

	[DllImport("user32.dll", EntryPoint = "IsClipboardFormatAvailable")]
	public static extern bool IsClipboardFormatAvailable(uint format);

	[DllImport("kernel32.dll", EntryPoint = "GetSystemTimes")]
	public static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

	[DllImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx")]
	public static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx memoryStatus);

	[DllImport("psapi.dll", EntryPoint = "GetProcessMemoryInfo", SetLastError = true)]
	public static extern bool GetProcessMemoryInfo(nint processHandle, ref ProcessMemoryCounters counters, uint size);

	[DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW")]
	public static extern uint PdhOpenQuery(nint dataSource, nint userData, out nint query);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
	public static extern uint PdhAddEnglishCounter(nint query, string counterPath, nint userData, out nint counter);

	[DllImport("pdh.dll", EntryPoint = "PdhCollectQueryData")]
	public static extern uint PdhCollectQueryData(nint query);

	[DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
	public static extern uint PdhGetFormattedCounterArray(nint query, uint counterType, ref uint bufferSize, out uint itemCount, nint buffer);

	[StructLayout(LayoutKind.Explicit, Size = 16)]
	private struct PdhFormattedCounterValue
	{
		[FieldOffset(0)]
		public uint Status;

		[FieldOffset(8)]
		public double DoubleValue;
	}

	[DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterValue")]
	private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint counterType, out PdhFormattedCounterValue value);

	public static bool TryReadPdhCounter(nint counter, out double value)
	{
		value = 0.0;
		if (counter == 0)
			return false;
		const uint formatDoubleNoCap = 0x200u | 0x8000u;
		if (PdhGetFormattedCounterValue(counter, formatDoubleNoCap, out _, out PdhFormattedCounterValue result) != 0)
			return false;
		if (result.Status > 1u || !double.IsFinite(result.DoubleValue))
			return false;
		value = result.DoubleValue;
		return true;
	}

	[DllImport("pdh.dll", EntryPoint = "PdhCloseQuery")]
	public static extern uint PdhCloseQuery(nint query);

	[DllImport("ole32.dll", EntryPoint = "OleInitialize")]
	public static extern int OleInitialize(nint reserved);

	[DllImport("ole32.dll", EntryPoint = "OleUninitialize")]
	public static extern void OleUninitialize();

	[DllImport("ole32.dll", EntryPoint = "RegisterDragDrop")]
	public static extern int RegisterDragDrop(nint hWnd, IDropTarget dropTarget);

	[DllImport("ole32.dll", EntryPoint = "RevokeDragDrop")]
	public static extern int RevokeDragDrop(nint hWnd);

	[DllImport("ole32.dll", EntryPoint = "DoDragDrop")]
	public static extern int DoDragDrop(IDataObject dataObject, IDropSource dropSource, uint allowedEffects, out uint effect);

	public static List<(string Name, double Value)> ReadGpuCounterArray(nint query)
	{
		var counters = new List<(string Name, double Value)>();
		using PdhCounterBuffer scratch = new();
		VisitGpuCounters(query, scratch, counters, static (items, name, value) =>
			items.Add((Marshal.PtrToStringUni(name) ?? string.Empty, value)));
		return counters;
	}

	public static List<(string Name, double Value)> ReadGpuCounterArray(nint query, PdhCounterBuffer scratch)
	{
		var counters = new List<(string Name, double Value)>();
		VisitGpuCounters(query, scratch, counters, static (items, name, value) =>
			items.Add((Marshal.PtrToStringUni(name) ?? string.Empty, value)));
		return counters;
	}

	public static unsafe void CollectGpuEngineUsage(nint query, GpuInstanceCache cache,
		List<(GpuEngineInstance? Instance, double Percent)> into, PdhCounterBuffer scratch)
	{
		into.Clear();
		VisitGpuCounters(query, scratch, (cache, into), static (destination, name, value) =>
		{
			if (name != 0)
			{
				var instance = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)name);
				destination.into.Add((destination.cache.GetOrParse(instance), value));
			}
		});
	}

	// PDH stores the instance names inside the same buffer as the counter values.
	private static unsafe void VisitGpuCounters<T>(nint query, PdhCounterBuffer scratch, T target, Action<T, nint, double> append)
	{
		uint bytes = 0;
		if (PdhGetFormattedCounterArray(query, PdhFormatDouble, ref bytes, out _, 0) != PdhMoreData || bytes == 0)
		{
			return;
		}
		scratch.Ensure(bytes);
		nint buffer = scratch.Buffer;
		if (PdhGetFormattedCounterArray(query, PdhFormatDouble, ref bytes, out uint count, buffer) != 0)
		{
			return;
		}
		var entries = (PdhCounterEntry*)buffer;
		for (int index = 0; index < count; index++)
		{
			PdhCounterEntry entry = entries[index];
			if (entry.Value.Status <= PdhNewData)
			{
				append(target, entry.Name, entry.Value.Data);
			}
		}
	}
}
