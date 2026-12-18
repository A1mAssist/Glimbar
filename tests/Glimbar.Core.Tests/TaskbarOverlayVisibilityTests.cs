using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarOverlayVisibilityTests
{
	private static readonly (int Left, int Top, int Right, int Bottom) Monitor = (0, 0, 1920, 1080);

	[Fact]
	public void LocalWindowDecidesVisibilityWithoutForegroundFallback()
	{
		Assert.True(TaskbarOverlayVisibility.IsBarVisible(true, true, false, false, true, false));
		Assert.True(TaskbarOverlayVisibility.IsBarVisible(true, true, false, false, false, false));
		Assert.False(TaskbarOverlayVisibility.IsBarVisible(true, false, true, true, false, true));
	}

	[Fact]
	public void MonitorMatchRequiresExactBounds()
	{
		Assert.True(TaskbarOverlayVisibility.IsOnMonitor(Monitor, (0, 0, 1920, 1080)));
		Assert.False(TaskbarOverlayVisibility.IsOnMonitor(Monitor, (0, 0, 2560, 1080)));
		Assert.False(TaskbarOverlayVisibility.IsOnMonitor(Monitor, (0, 1, 1920, 1080)));
	}

	[Fact]
	public void RemainingMonitorsUseForegroundOwnershipAndPrimaryIslandContent()
	{
		Assert.True(TaskbarOverlayVisibility.IsBarVisible(false, false, false, true, false, false));
		Assert.True(TaskbarOverlayVisibility.IsBarVisible(false, false, true, false, false, false));
		Assert.True(TaskbarOverlayVisibility.IsBarVisible(false, false, true, false, true, true));
		Assert.False(TaskbarOverlayVisibility.IsBarVisible(false, false, true, false, true, false));
		Assert.False(TaskbarOverlayVisibility.IsBarVisible(false, false, false, false, false, true));
	}

	[Fact]
	public void OnlyTrackedFullscreenWindowsObscureTheBar()
	{
		var fullscreen = Monitor;
		Assert.False(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, fullscreen, 48, false, true, true));
		Assert.False(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, fullscreen, 48, true, false, true));
		Assert.True(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, fullscreen, 48, true, true, true));
	}

	[Fact]
	public void CurrentFullscreenOcclusionHidesWithoutEdgeOverlap()
	{
		Assert.True(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, (200, 100, 1000, 600), 48, true, true, true));
	}

	[Fact]
	public void EdgeOverlapUsesExpandedBarThickness()
	{
		Assert.True(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, (0, 1032, 1920, 1080), 48, true, true, false));
		Assert.False(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Bottom, Monitor, (0, 1056, 1920, 1080), 48, true, true, false));
		Assert.True(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Left, Monitor, (0, 0, 48, 1080), 48, true, true, false));
		Assert.True(TaskbarOverlayVisibility.IsWindowObscuring(
			TaskbarEdgeGeometry.Edge.Right, Monitor, (1872, 0, 1920, 1080), 48, true, true, false));
	}
}
