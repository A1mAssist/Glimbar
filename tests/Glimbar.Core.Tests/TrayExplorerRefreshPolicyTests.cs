using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TrayExplorerRefreshPolicyTests
{
	[Fact]
	public void FailedExplorerImportsRetryQuicklyBeforeSettling()
	{
		Assert.Equal(1.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(1));
		Assert.Equal(2.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(2));
		Assert.Equal(4.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(3));
		Assert.Equal(8.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(4));
		Assert.Equal(10.0, TrayExplorerRefreshPolicy.GetNextDelaySeconds(5));
		Assert.Equal(TrayExplorerRefreshPolicy.SteadyDelaySeconds, TrayExplorerRefreshPolicy.GetNextDelaySeconds(0));
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds > 0.0);
		Assert.True(TrayExplorerRefreshPolicy.StartupDelaySeconds < 1.0);
	}
}
