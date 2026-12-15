using System.Runtime.InteropServices;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class CaptureRegionBoundaryTests
{
	[Fact]
	public void NativeRect_MatchesWin32LayoutAndUsesExclusiveRightAndBottomEdges()
	{
		var bounds = new NativeRect { Left = -120, Top = -10, Right = 80, Bottom = 50 };
		Assert.Equal(16, Marshal.SizeOf<NativeRect>());
		Assert.Equal(0, Marshal.OffsetOf<NativeRect>(nameof(NativeRect.Left)).ToInt32());
		Assert.Equal(4, Marshal.OffsetOf<NativeRect>(nameof(NativeRect.Top)).ToInt32());
		Assert.Equal(8, Marshal.OffsetOf<NativeRect>(nameof(NativeRect.Right)).ToInt32());
		Assert.Equal(12, Marshal.OffsetOf<NativeRect>(nameof(NativeRect.Bottom)).ToInt32());
		Assert.Equal((200, 60), (bounds.Width, bounds.Height));
		Assert.True(bounds.ContainsPoint(-120, -10));
		Assert.True(bounds.ContainsPoint(79, 49));
		Assert.False(bounds.ContainsPoint(80, 0));
		Assert.False(bounds.ContainsPoint(0, 50));
	}

	[Theory]
	[InlineData(0, 10)]
	[InlineData(10, 0)]
	[InlineData(-1, 10)]
	[InlineData(10, -1)]
	public void FitCaptureToMonitors_RejectsNonPositiveDimensions(int width, int height)
	{
		var result = WindowCaptureRegion.FitCaptureToMonitors(
			(10, 20, width, height),
			new[] { new PixelRect(0, 0, 100, 100) });

		Assert.Equal(default, result);
	}

	[Fact]
	public void FitCaptureToMonitors_UnionsEveryMonitorTheRegionTouches()
	{
		var result = WindowCaptureRegion.FitCaptureToMonitors(
			(90, -10, 20, 20),
			new[]
			{
				new PixelRect(0, -100, 100, 200),
				new PixelRect(100, -100, 100, 200)
			});

		Assert.Equal((0, -100, 200, 200), result);
	}

	[Fact]
	public void FitCaptureToMonitors_UsesTheNearestMonitorWhenThereIsNoOverlap()
	{
		var monitors = new[]
		{
			new PixelRect(-20, 0, 10, 10),
			new PixelRect(20, 0, 10, 10)
		};

		var result = WindowCaptureRegion.FitCaptureToMonitors((0, 0, 10, 10), monitors);

		Assert.Equal((-20, 0, 10, 10), result);
	}

	[Fact]
	public void FitCaptureToMonitors_LeavesBoundsUnchangedWhenThereAreNoMonitors()
	{
		var result = WindowCaptureRegion.FitCaptureToMonitors((5, -7, 30, 40), Array.Empty<PixelRect>());

		Assert.Equal((5, -7, 30, 40), result);
	}

	[Fact]
	public void ExpandCaptureBounds_AddsMarginWithoutLeavingTheMonitorBounds()
	{
		var result = WindowCaptureRegion.ExpandCaptureBounds((0, 0, 500, 300), (100, 50, 100, 60));

		Assert.Equal((0, 0, 360, 270), result);
	}

	[Fact]
	public void ExpandCaptureBounds_LeavesInvalidBoundsUnchanged()
	{
		var captureBounds = (X: 0, Y: 0, Width: 0, Height: 300);

		var result = WindowCaptureRegion.ExpandCaptureBounds(captureBounds, (100, 50, 100, 60));

		Assert.Equal(captureBounds, result);
	}

	[Fact]
	public void ExpandCaptureBounds_DoesNotOverflowNearIntMinimum()
	{
		int left = int.MinValue + 50;
		var captureBounds = (left, -200, 500, 500);
		var windowBounds = (int.MinValue + 200, -100, 10, 10);

		var result = WindowCaptureRegion.ExpandCaptureBounds(captureBounds, windowBounds);

		Assert.Equal((left, -200, 320, 270), result);
	}

	[Fact]
	public void GetAppBarBounds_ReservesTheRequestedEdgeAndThickness()
	{
		var bounds = new NativeRect { Left = -100, Top = 20, Right = 900, Bottom = 720 };

		Assert.Equal((-100, 20, -88, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 12, IslandSide.Left)));
		Assert.Equal((888, 20, 900, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 12, IslandSide.Right)));
		Assert.Equal((-100, 708, 900, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 12, IslandSide.Bottom)));
	}

	[Fact]
	public void GetAppBarBounds_CollapsesTheReservedEdgeForZeroThickness()
	{
		var bounds = new NativeRect { Left = -100, Top = 20, Right = 900, Bottom = 720 };

		Assert.Equal((-100, 20, -100, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 0, IslandSide.Left)));
		Assert.Equal((900, 20, 900, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 0, IslandSide.Right)));
		Assert.Equal((-100, 720, 900, 720), AsTuple(TaskbarAppBar.GetAppBarBounds(bounds, 0, IslandSide.Bottom)));
	}

	[Fact]
	public void TaskbarAppBarData_KeepsItsNativeFieldLayout()
	{
		int pointerSize = IntPtr.Size;
		int handleOffset = Marshal.OffsetOf<TaskbarAppBar.TaskbarAppBarData>(nameof(TaskbarAppBar.TaskbarAppBarData.WindowHandle)).ToInt32();
		int callbackOffset = Marshal.OffsetOf<TaskbarAppBar.TaskbarAppBarData>(nameof(TaskbarAppBar.TaskbarAppBarData.CallbackMessage)).ToInt32();
		int edgeOffset = Marshal.OffsetOf<TaskbarAppBar.TaskbarAppBarData>(nameof(TaskbarAppBar.TaskbarAppBarData.Edge)).ToInt32();
		int rectOffset = Marshal.OffsetOf<TaskbarAppBar.TaskbarAppBarData>(nameof(TaskbarAppBar.TaskbarAppBarData.Bounds)).ToInt32();
		int parameterOffset = Marshal.OffsetOf<TaskbarAppBar.TaskbarAppBarData>(nameof(TaskbarAppBar.TaskbarAppBarData.LParam)).ToInt32();

		Assert.Equal(pointerSize == 8 ? 8 : 4, handleOffset);
		Assert.Equal(handleOffset + pointerSize, callbackOffset);
		Assert.Equal(callbackOffset + sizeof(uint), edgeOffset);
		Assert.Equal(edgeOffset + sizeof(uint), rectOffset);
		Assert.Equal(rectOffset + Marshal.SizeOf<NativeRect>(), parameterOffset);
		Assert.Equal(parameterOffset + pointerSize, Marshal.SizeOf<TaskbarAppBar.TaskbarAppBarData>());
	}

	private static (int Left, int Top, int Right, int Bottom) AsTuple(NativeRect rect) =>
		(rect.Left, rect.Top, rect.Right, rect.Bottom);
}
