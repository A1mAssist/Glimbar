using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static class TaskViewWorkspace
{
	private const uint RestoreToMaximized = 2, AsyncPlacement = 4;
	private const uint ShowMaximized = 3, ShowWithoutActivation = 4, MinimizeWithoutActivation = 7;
	private const int ToolWindow = 0x80;

	[StructLayout(LayoutKind.Sequential)]
	private struct Placement
	{
		public uint Length, Flags, Show;
		public PixelPoint MinPosition, MaxPosition;
		public NativeRect Normal;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowPlacement(nint hwnd, ref Placement placement);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPlacement(nint hwnd, in Placement placement);

	private static long Started(uint pid)
	{
		try
		{
			using var process = Process.GetProcessById((int)pid);
			return process.StartTime.ToFileTimeUtc();
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return 0; }
	}

	// WINDOWPLACEMENT uses workspace coordinates, except for tool windows which use screen pixels.
	internal static NativeRect PlacementArea(MonitorInfo monitor, bool tool)
	{
		var work = monitor.WorkArea;
		if (tool) return work;
		int left = monitor.Bounds.Left, top = monitor.Bounds.Top;
		return new() { Left = left, Top = top, Right = left + work.Width, Bottom = top + work.Height };
	}

	private static bool IsTool(nint hwnd) => (Win32NativeApi.GetWindowLongPtr(hwnd, -20) & ToolWindow) != 0;

	internal static TaskViewPlacement? Capture(TaskViewSource window)
	{
		if (!window.Alive) return null;
		var placement = new Placement { Length = (uint)Marshal.SizeOf<Placement>() };
		var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		nint handle = Win32NativeApi.MonitorFromWindow(window.Handle, 2);
		if (!Win32NativeApi.GetMonitorInfo(handle, ref monitor) || !GetWindowPlacement(window.Handle, ref placement)) return null;
		var normal = placement.Normal;
		string device = Win32NativeApi.GetDeviceName(handle);
		long started = Started(window.Pid);
		if (device.Length == 0 || started == 0 || normal.Width < 1 || normal.Height < 1 || !window.Alive) return null;
		var area = PlacementArea(monitor, IsTool(window.Handle));
		bool minimized = Win32NativeApi.IsIconic(window.Handle);
		return new(window.Handle, window.Pid, started, device, Win32NativeApi.GetMonitorDpi(monitor),
			normal.Left - area.Left, normal.Top - area.Top, normal.Width, normal.Height, minimized,
			placement.Show == ShowMaximized || (minimized && (placement.Flags & RestoreToMaximized) != 0));
	}

	internal static NativeRect Fit(TaskViewPlacement saved, NativeRect area, uint dpi)
	{
		double scale = (double)dpi / saved.Dpi;
		int Scaled(int value, int min, int max) => (int)Math.Clamp(Math.Round(value * scale), min, max);
		int width = Scaled(saved.Width, 1, area.Width), height = Scaled(saved.Height, 1, area.Height);
		int x = area.Left + Scaled(saved.X, 0, area.Width - width);
		int y = area.Top + Scaled(saved.Y, 0, area.Height - height);
		return new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
	}

	internal static bool Restore(TaskViewSource window, TaskViewPlacement saved, List<MonitorInfo> monitors)
	{
		if (monitors.Count == 0 || !saved.Matches(window.Handle, window.Pid, Started(window.Pid))) return false;
		// A disconnected display falls back to the current primary's work area.
		return Place(window, saved, monitors[Win32NativeApi.FindMonitorIndex(monitors, saved.Device)], null);
	}

	internal static bool Place(TaskViewSource window, TaskViewPlacement saved, MonitorInfo monitor, TaskViewZone? zone)
	{
		var area = PlacementArea(monitor, IsTool(window.Handle));
		if (area.Width < 1 || area.Height < 1) return false;
		bool minimized = zone == null && saved.Minimized, maximized = zone == null && saved.Maximized;
		var placement = new Placement
		{
			Length = (uint)Marshal.SizeOf<Placement>(),
			Flags = AsyncPlacement | (minimized && maximized ? RestoreToMaximized : 0),
			Show = minimized ? MinimizeWithoutActivation : maximized ? ShowMaximized : ShowWithoutActivation,
			MinPosition = new() { X = -1, Y = -1 }, MaxPosition = new() { X = -1, Y = -1 },
			Normal = zone?.Bounds(area) ?? Fit(saved, area, Win32NativeApi.GetMonitorDpi(monitor))
		};
		return window.Alive && SetWindowPlacement(window.Handle, in placement);
	}
}
