using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController
{
	private const long ToolWindowStyle = 0x80;
	private const long AppWindowStyle = 0x40000;
	private const long NoActivateStyle = 0x8000000;
	private const uint OwnerWindow = 4u;
	private const uint ExtendedFrameBounds = 9u;
	private const uint NearestMonitor = 2u;
	private const uint ProcessQueryLimitedInformation = 4096u;

	private void UpdateMonitorForCursor()
	{
		Win32NativeApi.GetCursorPos(out PixelPoint cursor);
		nint monitor = Win32NativeApi.MonitorFromPoint(cursor, NearestMonitor);
		MonitorInfo info = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (monitor == 0 || !Win32NativeApi.GetMonitorInfo(monitor, ref info))
		{
			return;
		}
		NativeRect bounds = info.Bounds;
		_dpiScale = (float)Win32NativeApi.GetMonitorDpi(in info, 96u) / 96f;
		if (!_initialized)
		{
			_window.Create(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
			_window.SetVisible(false);
			_window.HitTest = delegate
			{
				return _selecting;
			};
			_window.LeftButtonChanged += HandleLeftButton;
			_window.MouseWheel += (int wheelDelta) =>
			{
				MoveSelection((wheelDelta <= 0) ? 1 : (-1));
			};
			_renderer.Initialize(_window.Handle, bounds.Width, bounds.Height);
			_initialized = true;
		}
		else if (!bounds.Equals(_monitorBounds))
		{
			_window.SetBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
			_renderer.Resize(bounds.Width, bounds.Height);
		}
		_monitorBounds = bounds;
		_refreshRate = Win32NativeApi.GetWindowRefreshRate(_window.Handle);
	}

	private void HandleLeftButton(bool pressed)
	{
		if (!pressed || !_selecting)
		{
			return;
		}
		PixelPoint cursor = _window.MousePosition;
		IReadOnlyList<SwitcherCard> cards = SwitcherLayout.BuildCards(SwitcherStyle, _windows.Select((RingWindow window) => (Width: window.Width, Height: window.Height)).ToList(), _animatedIndex, _monitorBounds.Width, _monitorBounds.Height);
		for (int index = cards.Count - 1; index >= 0; index--)
		{
			if (ContainsCardPoint(cards[index].Corners, cursor.X, cursor.Y))
			{
				nint selected = _windows[cards[index].Index].Handle;
				EndSelection();
				SelectionCompleted?.Invoke(selected);
				return;
			}
		}
		EndSelection();
		SelectionCompleted?.Invoke(0);
	}

	private static bool ContainsCardPoint(IReadOnlyList<(float X, float Y)> corners, float x, float y)
	{
		int winding = 0;
		for (int index = 0; index < 4; index++)
		{
			var (startX, startY) = corners[index];
			var (endX, endY) = corners[(index + 1) % 4];
			int side = Math.Sign((endX - startX) * (y - startY) - (endY - startY) * (x - startX));
			if (side != 0)
			{
				if (winding == 0)
				{
					winding = side;
				}
				else if (side != winding)
				{
					return false;
				}
			}
		}
		return true;
	}

	private (IReadOnlyList<RingWindow> Windows, bool FirstIsInFront) EnumerateWindows()
	{
		Dictionary<nint, (string Title, uint Pid)> details = new Dictionary<nint, (string, uint)>();
		List<nint> candidates = new List<nint>();
		char[] titleBuffer = new char[512];
		EnumWindows((nint windowHandle, nint callbackData) =>
		{
			GetWindowThreadProcessId(windowHandle, out var processId);
			var windowFacts = ReadWindowFacts(windowHandle, titleBuffer);
			if (GameWindowPredicate.IsGameWindow(windowFacts) && details.TryAdd(windowHandle, (windowFacts.Title, processId)))
			{
				candidates.Add(windowHandle);
			}
			return true;
		}, 0);
		var (ordered, firstIsInFront) = _windowOrder.OrderByRecency(candidates);
		return (Windows: ordered.Take(16).Select((nint windowHandle) =>
		{
			var (width, height) = GetWindowSize(windowHandle);
			return new RingWindow(windowHandle, details[windowHandle].Title, GetProcessPath(details[windowHandle].Pid), width, height);
		}).ToList(), FirstIsInFront: firstIsInFront);
	}

	internal static WindowFacts ReadWindowFacts(nint windowHandle, char[] titleBuffer)
	{
		long style = Win32NativeApi.GetWindowLongPtr(windowHandle, -20);
		int titleLength = WindowTitleReader.Read(windowHandle, titleBuffer);
		return new WindowFacts(
			Win32NativeApi.IsWindowVisible(windowHandle),
			Win32NativeApi.DwmGetWindowAttribute(windowHandle, 14u, out var cloaked, 4) == 0 && cloaked != 0,
			(style & ToolWindowStyle) != 0,
			(style & AppWindowStyle) != 0,
			GetWindow(windowHandle, OwnerWindow) != 0,
			(style & NoActivateStyle) != 0,
			titleLength > 0 ? new string(titleBuffer, 0, titleLength) : "");
	}

	private static (float W, float H) GetWindowSize(nint window)
	{
		if (Win32NativeApi.IsIconic(window))
		{
			WindowPlacement placement = new WindowPlacement
			{
				Length = (uint)Marshal.SizeOf<WindowPlacement>()
			};
			if (GetWindowPlacement(window, ref placement))
			{
				return (W: Math.Max(1, placement.NormalPosition.Width), H: Math.Max(1, placement.NormalPosition.Height));
			}
		}
		if (DwmGetWindowAttribute(window, ExtendedFrameBounds, out var frame, Marshal.SizeOf<NativeRect>()) == 0 && frame.Width > 0)
		{
			return (W: frame.Width, H: frame.Height);
		}
		if (!Win32NativeApi.GetWindowRect(window, out NativeRect bounds))
		{
			return (W: 800f, H: 500f);
		}
		return (W: Math.Max(1, bounds.Width), H: Math.Max(1, bounds.Height));
	}

	private static string? GetProcessPath(uint processId)
	{
		nint process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
		if (process == 0)
		{
			return null;
		}
		try
		{
			char[] buffer = new char[1024];
			int length = buffer.Length;
			return QueryFullProcessImageNameW(process, 0u, buffer, ref length) ? new string(buffer, 0, length) : null;
		}
		finally
		{
			CloseHandle(process);
		}
	}

	private delegate bool EnumWindowsProc(nint window, nint data);

	private struct WindowPlacement
	{
		public uint Length;
		public uint Flags;
		public uint ShowCommand;
		public PixelPoint MinPosition;
		public PixelPoint MaxPosition;
		public NativeRect NormalPosition;
	}

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint data);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	private static extern nint GetWindow(nint windowHandle, uint command);

	[DllImport("user32.dll", EntryPoint = "GetWindowPlacement")]
	private static extern bool GetWindowPlacement(nint window, ref WindowPlacement placement);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint window, uint attribute, out NativeRect bounds, int size);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
	private static extern nint OpenProcess(uint access, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
	private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] buffer, ref int length);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);
}
