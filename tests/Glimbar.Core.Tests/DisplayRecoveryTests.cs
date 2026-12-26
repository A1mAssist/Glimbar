using Glimbar.Core.UiSupport;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class DisplayRecoveryTests
{
	[Fact]
	public void MonitorBroadcastsShareOneWakeAndOneSettlingCheck()
	{
		var recovery = new DisplayRecovery();
		Assert.False(recovery.TryTake(0, out _));
		Assert.True(recovery.Schedule());
		Assert.False(recovery.Schedule());
		Assert.True(recovery.TryTake(1, out bool force));
		Assert.True(force);
		Assert.False(recovery.TryTake(1, out _));
		Assert.True(recovery.Schedule());
		Assert.True(recovery.TryTake(1.25, out force));
		Assert.False(force);
		Assert.False(recovery.TryTake(2.5, out _));
		Assert.True(recovery.TryTake(2.75, out force));
		Assert.False(force);
		Assert.False(recovery.TryTake(100, out _));
	}

	[Fact]
	public void WakeUpgradesPendingSignalAndChecksLateDockWithoutPolling()
	{
		var recovery = new DisplayRecovery();
		recovery.Schedule();
		recovery.TryTake(1, out _);
		Assert.True(recovery.Schedule());
		Assert.False(recovery.Schedule(resume: true));
		Assert.False(recovery.Schedule());
		Assert.True(recovery.TryTake(2, out bool force));
		Assert.True(force);
		Assert.True(recovery.TryTake(3.5, out force));
		Assert.False(force);
		Assert.False(recovery.TryTake(6.9, out _));
		Assert.True(recovery.TryTake(7, out force));
		Assert.False(force);
		Assert.False(recovery.TryTake(500, out _));
	}

	[Fact]
	public void FailedEnumerationBacksOffUntilDeadlineOrRealWake()
	{
		var recovery = new DisplayRecovery();
		recovery.Schedule(resume: true);
		Assert.True(recovery.TryTake(20, out bool force));
		Assert.True(force);
		recovery.RetryAt(22);
		Assert.False(recovery.TryTake(21.5, out _));
		Assert.True(recovery.TryTake(22, out force));
		Assert.True(force);
		recovery.RetryAt(52);
		Assert.True(recovery.Schedule(resume: true));
		Assert.True(recovery.TryTake(23, out force));
		Assert.True(force);
		Assert.True(recovery.TryTake(53, out force));
		Assert.False(force);
		Assert.False(recovery.TryTake(54, out _));
	}
}
