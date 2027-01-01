using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Platform.Graphics;

namespace Glimbar.Shell.Taskbar;

internal sealed class WorkAreaOverride
{
	public sealed record WorkAreaHold
	{
		public nint Monitor { get; set; }

		public NativeRect Set { get; set; }

		public NativeRect Before { get; set; }

		public WorkAreaHold(nint monitor, NativeRect set, NativeRect before)
		{
			this.Monitor = monitor;
			this.Set = set;
			this.Before = before;
		}

		public void Deconstruct(out nint monitor, out NativeRect set, out NativeRect before)
		{
			monitor = Monitor;
			set = Set;
			before = Before;
		}
	}

	private const uint _setWorkAreaAction = 47u;

	private const uint _updateIniFileFlag = 1u;

	private const int _maxLogCount = 12;

	private WorkAreaHold? _heldWorkArea;

	private int _logCount;

	public void ReleaseWorkArea(nint hwnd, TaskbarEdgeGeometry.Edge edge, NativeRect strip)
	{
		ExplorerCallThrottle.TryInvokeAction("the bar's strip held by hand", () =>
		{
			ApplyWorkAreaOverride(hwnd, edge, strip);
		});
	}

	private void ApplyWorkAreaOverride(nint hwnd, TaskbarEdgeGeometry.Edge edge, NativeRect strip)
	{
		using var scope = TaskbarAppBar.WorkAreaGate.EnterScope();
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(hwnd, ref monitorInfo))
		{
			return;
		}
		(int, int, int, int) work = ToBounds(monitorInfo.WorkArea);
		(int, int, int, int) stripBounds = ToBounds(strip);
		if (TaskbarEdgeGeometry.OverlapsWorkArea(edge, work, stripBounds))
		{
			var clippedArea = TaskbarEdgeGeometry.ClipWorkArea(edge, work, stripBounds);
			NativeRect bounds = new NativeRect
			{
				Left = clippedArea.Left,
				Top = clippedArea.Top,
				Right = clippedArea.Right,
				Bottom = clippedArea.Bottom
			};
			if (!SystemParametersInfo(47u, 1u, ref bounds, 0u))
			{
				LogOnce($"Taskbar: the work area of the screen at ({monitorInfo.Bounds.Left},{monitorInfo.Bounds.Top}) could not be set by hand ({Marshal.GetLastWin32Error()})");
				return;
			}
			WorkAreaHold? held = Volatile.Read(in _heldWorkArea);
			NativeRect before = held is not null && held.Monitor == hwnd ? held.Before : monitorInfo.WorkArea;
			Volatile.Write(ref _heldWorkArea, new WorkAreaHold(hwnd, bounds, before));
			LogOnce($"Taskbar: Windows kept the screen at ({monitorInfo.Bounds.Left},{monitorInfo.Bounds.Top}) whole after the strip was registered anew; its work area set by hand to {bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom}");
		}
	}

	public void RestoreWorkArea()
	{
		WorkAreaHold? held = Interlocked.Exchange(ref _heldWorkArea, null);
		if (held is null)
		{
			return;
		}
		ExplorerCallThrottle.TryInvokeAction("the work area set by hand given back", () =>
		{
			using var scope = TaskbarAppBar.WorkAreaGate.EnterScope();
			MonitorInfo monitorInfo = new MonitorInfo
			{
				Size = (uint)Marshal.SizeOf<MonitorInfo>()
			};
			if (!Win32NativeApi.GetMonitorInfo(held.Monitor, ref monitorInfo) || ToBounds(monitorInfo.WorkArea) != ToBounds(held.Set))
			{
				return;
			}
			NativeRect bounds = held.Before;
			if (SystemParametersInfo(_setWorkAreaAction, _updateIniFileFlag, ref bounds, 0u))
			{
				LogOnce($"Taskbar: the work area of the screen at ({monitorInfo.Bounds.Left},{monitorInfo.Bounds.Top}) given back ({bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom})");
			}
		}, true, 500);
	}

	public bool HasHeldWorkArea()
	{
		return Volatile.Read(in _heldWorkArea) is not null;
	}

	private void LogOnce(string message)
	{
		if (Interlocked.Increment(ref _logCount) <= 12)
		{
			AppLogger.Log(message);
		}
	}

	private static (int Left, int Top, int Right, int Bottom) ToBounds(NativeRect rect)
	{
		return (Left: rect.Left, Top: rect.Top, Right: rect.Right, Bottom: rect.Bottom);
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
	private static extern bool SystemParametersInfo(uint action, uint param, ref NativeRect rect, uint flags);
}
