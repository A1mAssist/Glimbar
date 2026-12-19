using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TrayExplorerRefreshPolicyTests
{
	[Fact]
	public void OwnedTrayStopsSteadyPolling()
	{
		Assert.Null(TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: true, imported: false, failedAttempts: 0));
		Assert.Null(TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: true, imported: true, failedAttempts: 5));
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds > 0.0);
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds < 1.0);
	}

	[Fact]
	public void ExplorerImportKeepsTheTwoSecondSteadyRefresh()
	{
		Assert.Equal(2.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: true, failedAttempts: 0));
		Assert.Equal(2.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: true, failedAttempts: 3));
	}

	[Fact]
	public void FailedExplorerImportsRetryQuicklyBeforeSettling()
	{
		Assert.Equal(1.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 0));
		Assert.Equal(1.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 1));
		Assert.Equal(2.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 2));
		Assert.Equal(4.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 3));
		Assert.Equal(8.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 4));
		Assert.Equal(10.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray: false, imported: false, failedAttempts: 5));
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds > 0.0);
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds < 1.0);
	}
}
