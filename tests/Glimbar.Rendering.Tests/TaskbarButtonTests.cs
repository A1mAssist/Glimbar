using Glimbar.Core.Common;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TaskbarButtonTests
{
	[Theory]
	[InlineData(-1920, 1020, 42, 17, -1878, 1037)]
	[InlineData(100, -1200, -15, -9, 85, -1209)]
	[InlineData(0, 1380, 1292, 16, 1292, 1396)]
	public void CapturedButtonCoordinatesStaySigned(int left, int top, int x, int y, int expectedX, int expectedY)
	{
		var point = TaskbarOverlayController.ButtonScreenPoint(new PixelPoint { X = x, Y = y }, left, top);
		Assert.Equal((expectedX, expectedY), (point.X, point.Y));
	}
}
