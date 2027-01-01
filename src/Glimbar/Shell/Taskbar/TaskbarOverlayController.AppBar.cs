using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private TaskbarAppBar? _appBar;
	private volatile bool _appBarReleased;
	private NativeRect _registeredAppBarBounds;
	private readonly WorkAreaOverride _workAreaOverride;
	private readonly WorkAreaRestoreMonitor _workAreaRestoreMonitor;
	private const long WorkAreaPollIntervalMilliseconds = 2000L;
	private const long WorkAreaRestoreIntervalMilliseconds = 10000L;
	private const int MaxWorkAreaRestoreLogCount = 12;
	private int _appBarEdgeOffset;
	private string? _appBarBlockerSummary;
	private int _appBarPlacementLogCount;
	private const int MaxAppBarPlacementLogCount = 12;

	private sealed class AppBarBlockerScan
	{
		public nint OverlayWindowHandle { get; }

		public (int Left, int Top, int Right, int Bottom) StripBounds { get; }

		public List<string> WindowDescriptions { get; } = new List<string>();

		public char[] ClassNameBuffer { get; } = new char[64];

		public AppBarBlockerScan(nint overlayWindowHandle, (int Left, int Top, int Right, int Bottom) stripBounds)
		{
			OverlayWindowHandle = overlayWindowHandle;
			StripBounds = stripBounds;
		}
	}

	private static readonly Win32NativeApi.EnumWindowsProc AppBarBlockerEnumerationCallback = CollectAppBarBlocker;

	internal sealed class WorkAreaRestoreMonitor
	{
		private long _lastPollTick;
		private long _lastRestoreTick;
		private int _restoreLogCount;

		internal bool TryBeginPoll(long tick, bool autoHideEnabled, bool appBarReleased, bool hasAppBar, NativeRect registeredBounds)
		{
			if (autoHideEnabled || appBarReleased || !hasAppBar || registeredBounds.Right <= registeredBounds.Left || tick - _lastPollTick < WorkAreaPollIntervalMilliseconds)
			{
				return false;
			}

			_lastPollTick = tick;
			return true;
		}

		internal bool TryBeginRestore(
			long tick,
			TaskbarEdgeGeometry.Edge edge,
			(int Left, int Top, int Right, int Bottom) workArea,
			NativeRect registeredBounds)
		{
			var stripBounds = (registeredBounds.Left, registeredBounds.Top, registeredBounds.Right, registeredBounds.Bottom);
			if (!TaskbarEdgeGeometry.OverlapsWorkArea(edge, workArea, stripBounds) || tick - _lastRestoreTick < WorkAreaRestoreIntervalMilliseconds)
			{
				return false;
			}

			_lastRestoreTick = tick;
			return true;
		}

		internal bool ShouldLogRestore() => ++_restoreLogCount <= MaxWorkAreaRestoreLogCount;
	}

	public void ReleaseAppBar()
	{
		_appBarReleased = true;
		_appBar?.Dispose();
		_workAreaOverride.RestoreWorkArea();
	}

	public void RefreshAppBar()
	{
		if (_autoHide)
		{
			_appBar?.Dispose();
			_workAreaOverride.RestoreWorkArea();
			SetWindowOrigin(GetEdgeCoordinate(_monitorInfo.Bounds));
		}
		else
		{
			var appBar = _appBar ?? throw new InvalidOperationException("The taskbar window has not been initialized.");
			NativeRect bounds = appBar.ReserveWorkArea(_monitorInfo.Bounds, _stripThicknessPixels, _side);
			if (_workAreaOverride.HasHeldWorkArea() && !AreRectanglesEqual(bounds, _registeredAppBarBounds))
			{
				_workAreaOverride.RestoreWorkArea();
			}
			_registeredAppBarBounds = bounds;
			_appBarReleased = false;
			LogAppBarPlacement(bounds);
			SetWindowOrigin(GetEdgeCoordinate(bounds));
		}
		SyncOverlayBounds();
	}

	public void UpdateOverlayBounds()
	{
		_monitorHandle = GetMonitorHandle();
		SyncOverlayBounds();
		NeedsRedraw = true;
	}

	private void SyncOverlayBounds()
	{
		_overlayWindow.SetBounds(_windowLeft, _windowTop, GetWindowWidthPixels(), GetWindowHeightPixels());
		_backdropCapture?.SetBounds(_windowLeft, _windowTop, GetWindowWidthPixels(), GetWindowHeightPixels());
		SyncGlassUnderlayBounds();
	}

	private static bool AreRectanglesEqual(NativeRect first, NativeRect second)
	{
		if (first.Left == second.Left && first.Top == second.Top && first.Right == second.Right)
		{
			return first.Bottom == second.Bottom;
		}
		return false;
	}

	public void RefreshAppBarBounds()
	{
		if (_autoHide || _appBarReleased || _appBar is not { } appBar || _registeredAppBarBounds.Right <= _registeredAppBarBounds.Left)
		{
			return;
		}
		long tick = Environment.TickCount64;
		if (!_workAreaRestoreMonitor.TryBeginPoll(tick, _autoHide, _appBarReleased, true, _registeredAppBarBounds))
		{
			return;
		}
		MonitorInfo currentMonitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(GetMonitorHandle(), ref currentMonitorInfo))
		{
			return;
		}
		(int Left, int Top, int Right, int Bottom) workArea = (currentMonitorInfo.WorkArea.Left, currentMonitorInfo.WorkArea.Top, currentMonitorInfo.WorkArea.Right, currentMonitorInfo.WorkArea.Bottom);
		if (!_workAreaRestoreMonitor.TryBeginRestore(tick, Edge, workArea, _registeredAppBarBounds))
		{
			return;
		}

		if (_workAreaRestoreMonitor.ShouldLogRestore())
		{
			AppLogger.Log($"Taskbar: Windows forgot the strip on the screen at ({currentMonitorInfo.Bounds.Left},{currentMonitorInfo.Bounds.Top}) "
				+ $"(work area {workArea.Left},{workArea.Top},{workArea.Right},{workArea.Bottom}, "
				+ $"strip {_registeredAppBarBounds.Left},{_registeredAppBarBounds.Top},{_registeredAppBarBounds.Right},{_registeredAppBarBounds.Bottom}); taken again");
		}
		appBar.Dispose();
		RefreshAppBar();
		_workAreaOverride.ReleaseWorkArea(GetMonitorHandle(), Edge, _registeredAppBarBounds);
	}

	private void LogAppBarPlacement(NativeRect appBarBounds)
	{
		TaskbarEdgeGeometry.Edge edge = Edge;
		NativeRect monitorBounds = _monitorInfo.Bounds;
		(int Left, int Top, int Right, int Bottom) screenBounds = (monitorBounds.Left, monitorBounds.Top, monitorBounds.Right, monitorBounds.Bottom);
		(int Left, int Top, int Right, int Bottom) appBarRect = (appBarBounds.Left, appBarBounds.Top, appBarBounds.Right, appBarBounds.Bottom);
		int edgeOffset = TaskbarEdgeGeometry.GetDistanceToEdge(edge, screenBounds, appBarRect);
		if (edgeOffset == 0)
		{
			if (_appBarEdgeOffset != 0)
			{
				_appBarEdgeOffset = 0;
				_appBarBlockerSummary = null;
				if (++_appBarPlacementLogCount <= MaxAppBarPlacementLogCount)
				{
					AppLogger.Log($"Taskbar: the strip is on the screen's {edge.ToString().ToLowerInvariant()} edge again ({monitorBounds.Left},{monitorBounds.Top})");
				}
			}
			return;
		}
		(int Left, int Top, int Right, int Bottom) stripBounds = TaskbarEdgeGeometry.GetStripRect(edge, screenBounds, appBarRect);
		string blockerSummary = DescribeVisibleAppBarBlockers(stripBounds);
		if (edgeOffset != _appBarEdgeOffset || blockerSummary != _appBarBlockerSummary)
		{
			_appBarEdgeOffset = edgeOffset;
			_appBarBlockerSummary = blockerSummary;
			if (++_appBarPlacementLogCount <= MaxAppBarPlacementLogCount)
			{
				AppLogger.Log($"Taskbar: Windows kept the strip {edgeOffset} px in from the {edge.ToString().ToLowerInvariant()} edge "
					+ $"of the screen at ({monitorBounds.Left},{monitorBounds.Top}) {monitorBounds.Right - monitorBounds.Left}x{monitorBounds.Bottom - monitorBounds.Top}: "
					+ $"another app bar holds that edge; standing there: {blockerSummary}");
			}
		}
	}

	private string DescribeVisibleAppBarBlockers((int Left, int Top, int Right, int Bottom) stripBounds)
	{
		AppBarBlockerScan scan = new AppBarBlockerScan(_overlayWindow.Handle, stripBounds);
		GCHandle scanHandle = GCHandle.Alloc(scan);
		try
		{
			Win32NativeApi.EnumWindows(AppBarBlockerEnumerationCallback, GCHandle.ToIntPtr(scanHandle));
		}
		finally
		{
			scanHandle.Free();
		}

		return scan.WindowDescriptions.Count > 0
			? string.Join(", ", scan.WindowDescriptions)
			: "no visible window";
	}

	private static bool CollectAppBarBlocker(nint windowHandle, nint callbackData)
	{
		if (GCHandle.FromIntPtr(callbackData).Target is not AppBarBlockerScan scan)
			return false;
		if (windowHandle == scan.OverlayWindowHandle
			|| !Win32NativeApi.IsWindowVisible(windowHandle)
			|| !Win32NativeApi.GetWindowRect(windowHandle, out NativeRect bounds))
		{
			return true;
		}

		if (bounds.Right <= scan.StripBounds.Left
			|| bounds.Left >= scan.StripBounds.Right
			|| bounds.Bottom <= scan.StripBounds.Top
			|| bounds.Top >= scan.StripBounds.Bottom)
		{
			return true;
		}

		int classNameLength = Win32NativeApi.GetClassName(windowHandle, scan.ClassNameBuffer, scan.ClassNameBuffer.Length);
		scan.WindowDescriptions.Add(TaskbarActivator.GetProcessName(windowHandle)
			+ " (" + new string(scan.ClassNameBuffer, 0, Math.Max(0, classNameLength)) + ")");
		return scan.WindowDescriptions.Count < 6;
	}

	private void HandleAppBarMessage(int message, nint appBarWindowHandle)
	{
		if (message == 1 && !_appBarReleased)
		{
			RefreshAppBar();
		}
	}
}
