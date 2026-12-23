using Glimbar.Platform.Windows;
using Xunit;

namespace Glimbar.Tests;

public sealed class OverviewDesktopServiceTests
{
	[Theory]
	[InlineData(19045, 6500, false)]
	[InlineData(22631, 6500, false)]
	[InlineData(26100, 2604, false)]
	[InlineData(26100, 2605, true)]
	[InlineData(26200, 8117, true)]
	[InlineData(26300, 9711, true)]
	[InlineData(26301, 9711, false)]
	public void ManagementRequiresAKnownShellBuild(int build, int revision, bool supported) =>
		Assert.Equal(supported, OverviewDesktopService.SupportsManagement(build, revision));

	[Fact]
	public void AdjacentDesktopUsesShellOrderWithoutWrapping()
	{
		OverviewDesktop[] desktops = [new(Guid.NewGuid(), "B", false), new(Guid.NewGuid(), "A", true), new(Guid.NewGuid(), "A", false)];
		Assert.Equal(desktops[0].Id, OverviewDesktopService.Adjacent(desktops, desktops[1].Id, -1));
		Assert.Equal(desktops[2].Id, OverviewDesktopService.Adjacent(desktops, desktops[1].Id, 1));
		Assert.Null(OverviewDesktopService.Adjacent(desktops, desktops[0].Id, -1));
		Assert.Null(OverviewDesktopService.Adjacent(desktops, desktops[2].Id, 1));
		Assert.Null(OverviewDesktopService.Adjacent(desktops, desktops[1].Id, 0));
	}

	[Fact]
	public void RemovalPrefersLeftThenRightAndRequiresAnExistingPair()
	{
		OverviewDesktop[] desktops = [new(Guid.NewGuid(), "A", false), new(Guid.NewGuid(), "B", false), new(Guid.NewGuid(), "C", true)];
		Assert.Equal(desktops[0].Id, OverviewDesktopService.RemovalFallback(desktops, desktops[1].Id));
		Assert.Equal(desktops[1].Id, OverviewDesktopService.RemovalFallback(desktops, desktops[0].Id));
		Assert.Null(OverviewDesktopService.RemovalFallback(desktops, Guid.NewGuid()));
		Assert.Null(OverviewDesktopService.RemovalFallback([desktops[2]], desktops[2].Id));
		Assert.Null(OverviewDesktopService.RemovalFallback([], desktops[2].Id));
	}
}
