using System.Net.NetworkInformation;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Services;

namespace Glimbar.Tests;

public sealed class ConnectivityMonitorTests
{
	[Fact]
	public void ClosingAndReopeningTheTaskbarStopsQueuedNetworkRefreshes()
	{
		int reads = 0, updates = 0;
		var clocks = new List<ManualClock>();
		for (int round = 1; round <= 3; round++)
		{
			var clock = new ManualClock();
			clocks.Add(clock);
			using var monitor = new NetworkStatusMonitor(clock, () => new NetworkSnapshot(NetworkKind.Wifi, ++reads));
			monitor.NetworkChanged += () => updates++;
			Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(30)), Assert.Single(clock.Schedules));
			foreach (var item in clocks) item.FireTick();
			monitor.Dispose();
			Assert.True(clock.Disposed);
			clock.FireTick();
			Assert.Equal((round, round), (reads, updates));
		}
	}

	[Fact]
	public void TimerStartsImmediatelyAndOnlyReschedulesWhenVisibilityChanges()
	{
		var clock = new ManualClock();
		var requests = new List<(string Host, int Timeout)>();
		using var monitor = new ConnectivityMonitor(clock, (host, timeout) =>
		{
			requests.Add((host, timeout));
			return Task.FromResult((IPStatus.Success, 17L));
		});
		var snapshots = new List<PingStats>();
		monitor.PingStatsChanged += () => snapshots.Add(monitor.PingStats);
		Assert.False(monitor.IsEnabled);
		Assert.Equal((Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan), Assert.Single(clock.Schedules));

		monitor.IsEnabled = true;
		monitor.IsEnabled = true;
		Assert.Equal(2, clock.Schedules.Count);
		Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(2)), clock.Schedules[^1]);
		clock.FireTick();
		Assert.Equal(("1.1.1.1", 1500), Assert.Single(requests));
		Assert.Equal(17d, Assert.Single(snapshots).Last);

		monitor.IsEnabled = false;
		Assert.Equal((Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan), clock.Schedules[^1]);
		clock.FireTick();
		Assert.Single(requests);
		Assert.Same(snapshots[0], monitor.PingStats);
	}

	[Fact]
	public async Task OnlyAChangeOfNormalizedHostResetsHistory()
	{
		string? contacted = null;
		using var monitor = new ConnectivityMonitor(new ManualClock(), (host, _) =>
		{
			contacted = host;
			return Task.FromResult((IPStatus.Success, 0L));
		});
		monitor.Host = "  local.invalid  ";
		monitor.IsEnabled = true;
		await monitor.SampleAsync();
		Assert.Equal("local.invalid", contacted);
		var first = monitor.PingStats;
		Assert.Equal(0d, first.Last);
		monitor.Host = "local.invalid";
		Assert.Same(first, monitor.PingStats);

		monitor.Host = " \t";
		Assert.Equal("1.1.1.1", monitor.Host);
		Assert.Same(PingStats.Empty, monitor.PingStats);
		await monitor.SampleAsync();
		monitor.Host = null;
		Assert.Equal("1.1.1.1", monitor.Host);
		Assert.True(monitor.PingStats.HasData);
	}

	[Fact]
	public async Task FailedRepliesAndExpectedExceptionsEachPublishOneLossAndReleaseTheProbe()
	{
		int count = 0;
		int changes = 0;
		using var monitor = new ConnectivityMonitor(new ManualClock(), (_, _) => ++count switch
		{
			1 => Task.FromResult((IPStatus.TimedOut, 0L)),
			2 => Task.FromException<(IPStatus, long)>(new PingException("Failed")),
			3 => throw new ArgumentException(),
			4 => throw new InvalidOperationException(),
			_ => Task.FromResult((IPStatus.Success, 23L))
		});
		monitor.PingStatsChanged += () => changes++;
		monitor.IsEnabled = true;
		for (int i = 0; i < 5; i++)
			await monitor.SampleAsync();

		Assert.Equal(5, changes);
		Assert.Equal(new double?[] { null, null, null, null, 23 }, monitor.PingStats.Samples);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SkipsOverlappingTicksAndDiscardsRepliesFromAnEarlierHost(bool switchBack)
	{
		var pending = new TaskCompletionSource<(IPStatus, long)>(TaskCreationOptions.RunContinuationsAsynchronously);
		int calls = 0;
		int changes = 0;
		using var monitor = new ConnectivityMonitor(new ManualClock(), (_, _) =>
			++calls == 1 ? pending.Task : Task.FromResult((IPStatus.Success, 37L)));
		monitor.PingStatsChanged += () => changes++;
		monitor.IsEnabled = true;
		Task first = monitor.SampleAsync();
		monitor.Host = "other.invalid";
		if (switchBack)
			monitor.Host = ConnectivityMonitor.DefaultHost;
		await monitor.SampleAsync();
		Assert.Equal(1, calls);

		pending.SetResult((IPStatus.Success, 10L));
		await first;
		Assert.Same(PingStats.Empty, monitor.PingStats);
		Assert.Equal(0, changes);
		await monitor.SampleAsync();
		Assert.Equal(37d, Assert.Single(monitor.PingStats.Samples));
		Assert.Equal(1, changes);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task HidingAllowsAPendingReplyButDisposalEndsPublication(bool dispose)
	{
		var clock = new ManualClock();
		var pending = new TaskCompletionSource<(IPStatus, long)>(TaskCreationOptions.RunContinuationsAsynchronously);
		int calls = 0;
		int changes = 0;
		using var monitor = new ConnectivityMonitor(clock, (_, _) =>
		{
			calls++;
			return pending.Task;
		});
		monitor.PingStatsChanged += () => changes++;
		monitor.IsEnabled = true;
		Task first = monitor.SampleAsync();
		if (dispose)
			monitor.Dispose();
		else
			monitor.IsEnabled = false;

		pending.SetResult((IPStatus.Success, 42L));
		await first;
		Assert.Equal(dispose ? 0 : 1, changes);
		Assert.Equal(dispose ? null : 42d, monitor.PingStats.Last);
		monitor.Dispose();
		Assert.True(clock.Disposed);
		monitor.IsEnabled = true;
		clock.FireTick();
		Assert.False(monitor.IsEnabled);
		Assert.Equal(1, calls);
	}

	// Keep the callback so the tests can deliver a tick already queued at shutdown.
	private sealed class ManualClock : TimeProvider, ITimer
	{
		private Action? _tick;
		public List<(TimeSpan Due, TimeSpan Period)> Schedules { get; } = [];
		public bool Disposed { get; private set; }

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			_tick = () => callback(state);
			Change(dueTime, period);
			return this;
		}

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			Schedules.Add((dueTime, period));
			return true;
		}

		public void FireTick() => _tick?.Invoke();
		public void Dispose() => Disposed = true;
		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}
}
