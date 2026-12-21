using Glimbar.Core.Devices;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class ControllerBatteryScanPolicyTests
{
	[Fact]
	public void ConnectedDevicesKeepTheBatteryRefreshCadence()
	{
		Assert.Equal(120.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(1, 0));
		Assert.Equal(120.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(3, 5));
	}

	[Fact]
	public void EmptyScansBackOffToMinutes()
	{
		Assert.Equal(120.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(0, 0));
		Assert.Equal(120.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(0, 1));
		Assert.Equal(300.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(0, 2));
		Assert.Equal(600.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(0, 3));
		Assert.Equal(600.0, ControllerBatteryScanPolicy.GetNextDelaySeconds(0, 10));
	}

	[Fact]
	public void OpeningDevicesRefreshesAfterAGapButNotOnEveryFrame()
	{
		Assert.True(ControllerBatteryScanPolicy.ShouldRefreshForViewer(100.0, 90.0, 50.0));
		Assert.False(ControllerBatteryScanPolicy.ShouldRefreshForViewer(100.0, 99.9, 50.0));
		Assert.False(ControllerBatteryScanPolicy.ShouldRefreshForViewer(100.0, 90.0, 90.0));
	}

	[Fact]
	public void EmptyScheduledSweepsSleepWhenNoViewerIsLooking()
	{
		Assert.True(ControllerBatteryScanPolicy.ViewerIdleSeconds < ControllerBatteryScanPolicy.IdleIntervalSeconds);
		Assert.True(ControllerBatteryScanPolicy.ViewerIdleSeconds > ControllerBatteryScanPolicy.ViewerRefreshGapSeconds);
	}
}
