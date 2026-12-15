using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal static class AltTabWindowOrderQuery
{
	private struct AltTabWindowPlacement
	{
		public int _length;

		public int _flags;

		public int _showCommand;

		public PixelPoint _minPosition;

		public PixelPoint _maxPosition;

		public NativeRect _normalPosition;
	}

	private const int RestoreWindow = 9;
	private const int ShowMaximized = 3;
	private const uint KeepZOrder = 4u;
	private const uint DoNotActivate = 16u;

	[DllImport("user32.dll", EntryPoint = "GetWindowPlacement")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetWindowPlacement(nint hwnd, ref AltTabWindowPlacement placement);

	public static bool EnsureWindowOnMonitor(nint hwnd, nint monitor)
	{
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (monitor == 0 || Win32NativeApi.IsIconic(hwnd) || !Win32NativeApi.GetMonitorInfo(monitor, ref monitorInfo) || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return false;
		}
		var workArea = new ScreenRect(monitorInfo.WorkArea.Left, monitorInfo.WorkArea.Top, monitorInfo.WorkArea.Right, monitorInfo.WorkArea.Bottom);
		var window = new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
		if (RectPlacement.IsCenterInside(window, workArea))
		{
			return false;
		}
		var placement = new AltTabWindowPlacement
		{
			_length = Marshal.SizeOf<AltTabWindowPlacement>()
		};
		bool wasMaximized = GetWindowPlacement(hwnd, ref placement) && placement._showCommand == ShowMaximized;
		if (wasMaximized)
		{
			Win32NativeApi.ShowWindow(hwnd, RestoreWindow);
			if (Win32NativeApi.GetWindowRect(hwnd, out bounds))
			{
				window = new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
			}
		}
		ScreenRect target = RectPlacement.RecenterIfOutside(window, workArea);
		Win32NativeApi.SetWindowPos(hwnd, 0, target.Left, target.Top, target.Width, target.Height, KeepZOrder | DoNotActivate);
		if (wasMaximized)
		{
			Win32NativeApi.ShowWindow(hwnd, ShowMaximized);
		}
		return true;
	}
}
