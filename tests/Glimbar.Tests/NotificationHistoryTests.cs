using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;
using Glimbar.Services;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class NotificationHistoryTests
{
	private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

	[Fact]
	public async Task IconEvictionAndShutdownReleaseOriginalsButKeepDeliveredCopies()
	{
		using var bitmap = new SKBitmap(3, 3);
		bitmap.Erase(SKColors.Coral);
		using var resolver = new NotificationIconResolver();
		using var first = SKImage.FromBitmap(bitmap);
		using var copy = await resolver.CopySenderIconAsync("mail", () => Task.FromResult<SKImage?>(first));
		Assert.NotNull(copy);
		using var reused = await resolver.CopySenderIconAsync("MAIL", () => throw new InvalidOperationException());
		Assert.NotNull(reused);
		using var last = SKImage.FromBitmap(bitmap);
		for (int i = 0; i < 64; i++)
		{
			using var next = await resolver.CopySenderIconAsync($"app-{i}", () => Task.FromResult<SKImage?>(i == 63 ? last : null));
		}
		Assert.Equal(IntPtr.Zero, first.Handle);
		Assert.NotEqual(IntPtr.Zero, last.Handle);
		resolver.Dispose();
		Assert.Equal(IntPtr.Zero, last.Handle);
		using var pixels = SKBitmap.FromImage(copy);
		Assert.Equal(SKColors.Coral, pixels.GetPixel(0, 0));
		Assert.NotEqual(IntPtr.Zero, reused.Handle);
	}

	[Fact]
	public async Task OnePendingIconLoadCanFinishAfterShutdownWithoutLeakingOrInvalidatingEitherReader()
	{
		using var bitmap = new SKBitmap(3, 3);
		using var original = SKImage.FromBitmap(bitmap);
		using var cache = new NotificationIconResolver();
		var pending = new TaskCompletionSource<SKImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
		int loads = 0;
		Task<SKImage?> Load() { loads++; return pending.Task; }
		var a = cache.CopySenderIconAsync("Mail", Load);
		var b = cache.CopySenderIconAsync("mail", Load);
		cache.Dispose();
		Assert.Null(await cache.CopySenderIconAsync("new", Load));
		pending.SetResult(original);
		using var first = await a;
		using var second = await b;
		Assert.Equal(1, loads);
		Assert.NotNull(first);
		Assert.NotNull(second);
		Assert.NotSame(first, second);
		Assert.Equal(IntPtr.Zero, original.Handle);
	}

	[Fact]
	public void UpdatedTimestampDoesNotConsumeAnExtraIdSlot()
	{
		var history = new NotificationHistory();
		history.Record(1, Start);
		history.Record(1, Start.AddSeconds(1));
		for (uint id = 2; id <= 400; id++) history.Record(id, Start);
		Assert.False(history.WasRecordedAt(1, Start));
		Assert.True(history.WasRecordedAt(1, Start.AddSeconds(1)));
		history.Record(401, Start);
		Assert.False(history.WasRecordedAt(1, Start.AddSeconds(1)));
		Assert.True(history.WasRecordedAt(2, Start));
	}

	[Theory]
	[InlineData(-1, false)]
	[InlineData(0, true)]
	[InlineData(120, true)]
	[InlineData(121, false)]
	public void DuplicateWindowIncludesBothEndpointsAndHandlesClockRollback(int seconds, bool suppressed)
	{
		var history = new NotificationHistory();
		Assert.False(history.TrySuppressDuplicate(1, "Mail", "Title", "Body", new HashSet<uint> { 1 }, Start));
		Assert.Equal(suppressed, history.TrySuppressDuplicate(2, "Mail", "Title", "Body", new HashSet<uint> { 2 }, Start.AddSeconds(seconds)));
	}

	[Fact]
	public void OnlyReplacementsAreSuppressedAndTheReplacementIdBecomesCurrent()
	{
		var history = new NotificationHistory();
		bool Suppress(uint id, params uint[] visible) =>
			history.TrySuppressDuplicate(id, "Mail", "Title", "Body", visible.ToHashSet(), Start);
		Assert.False(Suppress(1, 1));
		Assert.False(Suppress(2, 1, 2));
		Assert.True(Suppress(3, 2, 3));
		Assert.False(Suppress(4, 2, 3, 4));
		Assert.False(history.TrySuppressDuplicate(5, "Chat", "Title", "Body", new HashSet<uint>(), Start));
	}

	[Fact]
	public void HighVolumeKeepsTheInclusiveWindowAndRefreshesReplacementsOnly()
	{
		var history = new NotificationHistory();
		var visible = new HashSet<uint>();
		for (uint id = 1; id <= 2000; id++)
			Assert.False(history.TrySuppressDuplicate(id, "Mail", $"Title {id}", "Body", visible, Start));
		Assert.True(history.TrySuppressDuplicate(2001, "Mail", "Title 1", "Body", visible, Start.AddSeconds(120)));
		Assert.False(history.TrySuppressDuplicate(2002, "Mail", "Title 2000", "Body", visible, Start.AddSeconds(121)));
		Assert.True(history.TrySuppressDuplicate(2003, "Mail", "Title 1", "Body", visible, Start.AddSeconds(122)));
		Assert.False(history.TrySuppressDuplicate(2004, "Mail", "Title 1", "Body", visible, Start.AddSeconds(243)));
	}

	[Fact]
	public void ExpiringASiblingLeavesTheRefreshedDuplicateInTheIndex()
	{
		var history = new NotificationHistory();
		bool Record(uint id, int second, params uint[] visible) =>
			history.TrySuppressDuplicate(id, "Chat", "same", "text", visible.ToHashSet(), Start.AddSeconds(second));
		Assert.False(Record(1, 0, 1));
		Assert.False(Record(2, 1, 1, 2));
		Assert.False(Record(3, 2, 1, 2, 3));
		Assert.True(Record(4, 15, 2, 3, 4));
		history.ExpireRecent(Start.AddSeconds(122));
		Assert.True(Record(5, 122, 4, 5));
		Assert.True(Record(6, 123, 5, 6));
		history.ClearRecent();
		Assert.False(Record(7, 124, 7));
	}

	[Fact]
	public void ClockRollbackDropsOnlyEntriesFromTheFuture()
	{
		var history = new NotificationHistory();
		var visible = new HashSet<uint>();
		Assert.False(history.TrySuppressDuplicate(1, "Mail", "A", "", visible, Start));
		Assert.False(history.TrySuppressDuplicate(2, "Mail", "B", "", visible, Start.AddSeconds(30)));
		Assert.True(history.TrySuppressDuplicate(3, "Mail", "A", "", visible, Start.AddSeconds(10)));
		Assert.False(history.TrySuppressDuplicate(4, "Mail", "B", "", visible, Start.AddSeconds(11)));
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(true, true)]
	[InlineData(false, false)]
	public void MirroringStopsPollingThenResumesWithoutReplayingOldToasts(bool enabled, bool idle)
	{
		var clock = new PollClock();
		using var listener = new NotificationListenerService { MirrorNotifications = enabled };
		listener.StartPolling(clock);
		if (idle) listener.SetPollInterval(TimeSpan.FromSeconds(12));
		Assert.Equal(enabled ? TimeSpan.FromSeconds(idle ? 12 : 3) : Timeout.InfiniteTimeSpan, clock.Period);
		listener.MirrorNotifications = false;
		listener.SetPollInterval(TimeSpan.FromSeconds(3));
		Assert.Equal(Timeout.InfiniteTimeSpan, clock.Due);
		Assert.Equal(Timeout.InfiniteTimeSpan, clock.Period);
		listener.MirrorNotifications = true;
		Assert.Equal(TimeSpan.Zero, clock.Due);
		Assert.Equal(TimeSpan.FromSeconds(3), clock.Period);
		var now = DateTimeOffset.UtcNow;
		Assert.False(listener.TryRecordNotification(1, Start, 2));
		Assert.False(listener.TryRecordNotification(2, now, 0));
		Assert.True(listener.TryRecordNotification(2, now, 2));
		Assert.False(listener.TryRecordNotification(2, now, 2));
		int delivered = 0;
		listener.NotificationReceived += _ => delivered++;
		var notice = new NotificationItem(2, "Mail", "mail", "Title", "Body", null);
		listener.DeliverNotification(notice, 0);
		listener.DeliverNotification(notice, 2);
		Assert.Equal(1, delivered);
	}

	private sealed class PollClock : TimeProvider, ITimer
	{
		public TimeSpan Due, Period;
		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			Change(dueTime, period);
			return this;
		}
		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			(Due, Period) = (dueTime, period);
			return true;
		}
		public void Dispose() { }
		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	[Fact]
	public async Task LateDeliveryAfterShutdownReleasesTheImageAndDoesNotRestartListening()
	{
		var service = new NotificationListenerService();
		int deliveries = 0;
		service.NotificationReceived += _ => deliveries++;
		service.DeliverNotification(new NotificationItem(1, "Mail", "mail", "Title", "Body", null));
		service.Dispose();
		service.Dispose();
		await service.StartAsync();
		Assert.Equal(NotificationAccess.Unavailable, service.Access);
		using var bitmap = new SKBitmap(4, 4);
		using var icon = SKImage.FromBitmap(bitmap);
		service.DeliverNotification(new NotificationItem(2, "Mail", "mail", "Title", "Body", icon));
		Assert.Equal(1, deliveries);
		Assert.Equal(IntPtr.Zero, icon.Handle);
	}
}
