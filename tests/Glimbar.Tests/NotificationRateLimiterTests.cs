using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class NotificationRateLimiterTests
{
	[Fact]
	public void SuppressionRestartsOnEachAttemptAndEndsAfterAQuietPeriod()
	{
		var limiter = new NotificationRateLimiter();
		for (int time = 0; time < 6; time++) Assert.True(limiter.TryAcquire("mail", time));
		Assert.False(limiter.TryAcquire("mail", 6));
		Assert.True(limiter.RateLimited);
		Assert.False(limiter.TryAcquire("mail", 905));
		Assert.False(limiter.RateLimited);
		Assert.True(limiter.TryAcquire("chat", 906));
		Assert.False(limiter.TryAcquire("mail", 906));
		Assert.True(limiter.TryAcquire("mail", 1806));
	}

	[Fact]
	public void LongWindowExpiresAtOneHourAndClockRollbackResetsTheKey()
	{
		var limiter = new NotificationRateLimiter();
		for (int i = 0; i < 12; i++) Assert.True(limiter.TryAcquire("chat", i * 300));
		Assert.True(limiter.TryAcquire("chat", 3600));
		Assert.False(limiter.TryAcquire("chat", 3601));
		Assert.True(limiter.TryAcquire("chat", 5));
	}
}
