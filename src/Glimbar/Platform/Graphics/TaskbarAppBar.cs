using System;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal sealed class TaskbarAppBar : IDisposable
{
	public struct TaskbarAppBarData
	{
		public uint Size;

		public nint WindowHandle;

		public uint CallbackMessage;

		public uint Edge;

		public NativeRect Bounds;

		public nint LParam;
	}

	private const uint AppBarNew = 0;
	private const uint AppBarRemove = 1;
	private const uint AppBarQueryPosition = 2;
	private const uint AppBarSetPosition = 3;

	private const uint AppBarEdgeLeft = 0;
	private const uint AppBarEdgeRight = 2;
	private const uint AppBarEdgeBottom = 3;

	public const int AppBarPositionChanged = 1;

	private readonly nint _taskbarHwnd;

	private bool _registered;
	private volatile bool _enabled;

	public uint CallbackMessageId { get; } = Win32NativeApi.RegisterWindowMessage("Glimbar.TaskbarAppBar");

	public TaskbarAppBar(nint taskbarHwnd)
	{
		_taskbarHwnd = taskbarHwnd;
	}

	public NativeRect ReserveWorkArea(NativeRect monitorBounds, int thickness, IslandSide side)
	{
		TaskbarAppBarData data = BuildPositionData(monitorBounds, thickness, side);
		_enabled = true;

		if (!ExplorerCallThrottle.TryInvoke(
				"the room for Glimbar's bar",
				() => SetAppBarPosition(data, thickness, side),
				out NativeRect result,
				true))
		{
			return data.Bounds;
		}

		return result;
	}

	public NativeRect ReserveBottomWorkArea(NativeRect monitorBounds, int thickness)
	{
		return ReserveWorkArea(monitorBounds, thickness, IslandSide.Bottom);
	}

	internal static NativeRect GetAppBarBounds(NativeRect rect, int thickness, IslandSide side)
	{
		switch (side)
		{
			case IslandSide.Left:
				rect.Right = rect.Left + thickness;
				break;
			case IslandSide.Right:
				rect.Left = rect.Right - thickness;
				break;
			default:
				rect.Top = rect.Bottom - thickness;
				break;
		}

		return rect;
	}

	private TaskbarAppBarData BuildPositionData(NativeRect rect, int thickness, IslandSide side)
	{
		TaskbarAppBarData data = CreateAppBarData();
		data.Edge = side switch
		{
			IslandSide.Left => AppBarEdgeLeft,
			IslandSide.Right => AppBarEdgeRight,
			_ => AppBarEdgeBottom
		};
		data.Bounds = GetAppBarBounds(rect, thickness, side);
		return data;
	}

	private NativeRect SetAppBarPosition(TaskbarAppBarData data, int thickness, IslandSide side)
	{
		if (!_registered)
		{
			TaskbarAppBarData registrationData = CreateAppBarData();
			registrationData.CallbackMessage = CallbackMessageId;
			_registered = SHAppBarMessage(AppBarNew, ref registrationData) != 0;
			if (!_registered)
			{
				AppLogger.Log("Taskbar: Windows refused the app bar");
			}
		}

		SHAppBarMessage(AppBarQueryPosition, ref data);
		data.Bounds = GetAppBarBounds(data.Bounds, thickness, side);
		SHAppBarMessage(AppBarSetPosition, ref data);
		return data.Bounds;
	}

	public void Dispose()
	{
		if (!_enabled)
		{
			return;
		}

		_enabled = false;
		ExplorerCallThrottle.TryInvokeAction("the room given back", () =>
		{
			if (!_registered)
			{
				return;
			}

			TaskbarAppBarData registrationData = CreateAppBarData();
			SHAppBarMessage(AppBarRemove, ref registrationData);
			_registered = false;
		}, true, 500);
	}

	private TaskbarAppBarData CreateAppBarData()
	{
		return new TaskbarAppBarData
		{
			Size = (uint)Marshal.SizeOf<TaskbarAppBarData>(),
			WindowHandle = _taskbarHwnd
		};
	}

	[DllImport("shell32.dll", EntryPoint = "SHAppBarMessage")]
	private static extern nuint SHAppBarMessage(uint message, ref TaskbarAppBarData data);
}
