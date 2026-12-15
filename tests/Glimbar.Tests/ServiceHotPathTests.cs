using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

[Collection(nameof(ServiceLogCollection))]
public sealed class ServiceHotPathTests
{
	private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
	private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

	[Fact]
	public void LyricsDrawerDetectsMediaTextAndSourceChangesBetweenFrames()
	{
		var lyrics = new LyricsService.LyricsResult("Track", null, true);
		var view = new LyricsView(MediaSnapshot.Empty, lyrics, true);
		LyricsView? last = view;
		Assert.True(last == new LyricsView(MediaSnapshot.Empty, lyrics, true));
		Assert.False(last == (view with { Enabled = false }));
		Assert.False(last == (view with { MusicSource = false }));
		Assert.False(last == (view with { Media = MediaSnapshot.Empty with { Title = "New track" } }));
		Assert.False(last == (view with { Lyrics = new LyricsService.LyricsResult("New track", null, true) }));
	}

	[Fact]
	public void OnlyIdenticalClockReportsReuseTheSnapshot()
	{
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(12), TimeSpan.FromMinutes(3), DateTimeOffset.UnixEpoch, true);
		var previous = new MediaSnapshot(true, true, "Song", "Artist", "App", timeline, true, true, false, 2, "Album");
		var clock = new MediaSession.MediaClock(true, timeline, true, true, false);
		Assert.Same(previous, MediaSession.ApplyClock(previous, clock));
		foreach (var next in new[]
		{
			clock with { IsPlaying = false }, clock with { CanSeek = false }, clock with { CanSkipNext = false },
			clock with { CanSkipPrevious = true }, clock with { Timeline = timeline with { Rate = 0.75 } },
			clock with { Timeline = timeline with { IsPlaying = false } },
			clock with { Timeline = timeline with { Position = TimeSpan.FromSeconds(14) } },
			clock with { Timeline = timeline with { Duration = TimeSpan.FromMinutes(2) } },
			clock with { Timeline = timeline with { LastUpdated = timeline.LastUpdated.AddTicks(1) } },
			clock with { Timeline = timeline with { LastUpdated = timeline.LastUpdated.ToOffset(TimeSpan.FromHours(1)) } }
		})
		{
			var actual = MediaSession.ApplyClock(previous, next);
			Assert.NotSame(previous, actual);
			Assert.Equal(previous with { Timeline = next.Timeline, IsPlaying = next.IsPlaying, CanSeek = next.CanSeek,
				CanSkipNext = next.CanSkipNext, CanSkipPrevious = next.CanSkipPrevious }, actual);
			Assert.True(next.Timeline.LastUpdated.EqualsExact(actual.Timeline.LastUpdated));
		}
		Assert.Equal(timeline, previous.Timeline);
	}

	[Fact]
	public void MediaRetryTimersFollowTheLatestTrackAndStopOnShutdown()
	{
		var clock = new ManualClock();
		using var service = new MediaSession(clock);
		var track = typeof(MediaSession).GetMethod("ScheduleRetries", Instance)!.CreateDelegate<Action>(service);
		var length = typeof(MediaSession).GetMethod("ScheduleTrackRetries", Instance)!.CreateDelegate<Action<int>>(service);
		var error = typeof(MediaSession).GetMethod("ScheduleErrorRetry", Instance)!.CreateDelegate<Action<TimeSpan>>(service);
		for (int i = 0; i < 100; i++) track();
		Assert.Equal([800d, 2500d], clock.Timers.Select(timer => timer.Delay.TotalMilliseconds));
		Assert.All(clock.Timers, timer => Assert.Equal(100, timer.Changes));
		length(3);
		track();
		error(TimeSpan.FromSeconds(5));
		error(TimeSpan.FromMilliseconds(250));
		Assert.Equal([800d, 2500d, 6000d, 250d], clock.Timers.Select(timer => timer.Delay.TotalMilliseconds));
		Assert.All(clock.Timers, timer => Assert.Equal(Timeout.InfiniteTimeSpan, timer.Period));
		service.Dispose();
		track();
		Assert.All(clock.Timers, timer => { Assert.True(timer.Disposed); timer.Fire(); });
		Assert.Equal(0, typeof(MediaSession).GetField("_refreshScheduled", Instance)!.GetValue(service));
	}

	[Fact]
	public void MatchingArtworkRequiresAllBytesAndDistinguishesRemovedCovers()
	{
		var matches = typeof(MediaSession).GetMethod("ArtworkMatches", Static)!.CreateDelegate<Func<byte[]?, byte[]?, bool>>();
		byte[] first = new byte[256 * 1024];
		var next = first.ToArray();
		Assert.True(matches(first, next));
		next[^1] = 1;
		Assert.False(matches(first, next));
		Assert.False(matches(first, null));
		Assert.False(matches(null, []));
		Assert.True(matches(null, null));
	}

	[Fact]
	public void BluetoothShutdownIgnoresLateDeviceUpdatesAndStopsEachWatcherOnce()
	{
		using var service = new BluetoothDeviceService();
		var type = typeof(BluetoothDeviceService);
		var update = type.GetMethod("UpdateDevice", Instance)!;
		var properties = new Dictionary<string, object> { ["System.Devices.Aep.IsPaired"] = true };
		update.Invoke(service, ["id", "Headset", properties, true, false]);
		var devices = service.GetConnectedDevices();
		Assert.Single(devices);
		var stops = (List<Action>)type.GetField("_stopWatchers", Instance)!.GetValue(service)!;
		int stopped = 0;
		stops.Add(() => { stopped++; throw new InvalidOperationException("already stopped"); });
		stops.Add(() => stopped++);
		service.DeviceChanged += (_, _) => Assert.Fail("Device event after shutdown");
		service.Dispose();
		service.Dispose();
		update.Invoke(service, ["id", "Changed name", properties, false, false]);
		type.GetMethod("RemoveDevice", Instance)!.Invoke(service, ["id"]);
		Assert.Same(devices, service.GetConnectedDevices());
		Assert.Equal(2, stopped);
		Assert.Empty(stops);
	}

	[Fact]
	public void BatteryTimersIgnoreQueuedScansAfterShutdown()
	{
		var clock = new ManualClock();
		int checks = 0;
		using var monitor = new PeripheralBatteryMonitor(() => { checks++; return false; }, _ => Assert.Fail(), clock);
		var start = Assert.Single(clock.Timers, timer => timer.Period == TimeSpan.FromMinutes(2));
		Assert.Equal(TimeSpan.FromSeconds(5), start.Delay);
		monitor.Start();
		Assert.Equal(TimeSpan.FromSeconds(2), start.Delay);
		start.Fire();
		monitor.Dispose();
		monitor.Start();
		Assert.All(clock.Timers, timer => { Assert.True(timer.Disposed); timer.Fire(); });
		Assert.Equal(1, checks);
	}

	[Fact]
	public void CombinedHeadsetReadingsKeepZeroAndUnknownDistinct()
	{
		for (int i = 0; i < 256; i++)
		{
			int? left = i / 16 <= 10 ? i / 16 * 10 : null;
			int? right = i % 16 <= 10 ? i % 16 * 10 : null;
			var report = AppleBatteryParser.ParseReport([7, 0, 0, 6, 32, 0, (byte)i, 0]);
			Assert.NotNull(report);
			Assert.Equal(new[] { left, right }.Max(), report.Value.Level);
		}
	}

	[Fact]
	public void PanelRefreshesWhenUnseenMembershipOrSessionFieldsChangeInPlace()
	{
		var now = DateTimeOffset.UnixEpoch;
		var board = AgentSessionCollection.Empty
			.ApplySignal(new AgentSignal(AgentKind.Codex, "a", @"C:\user\folder\", AgentSignalKind.Start), now)
			.ApplySignal(new AgentSignal(AgentKind.Codex, "b", "dir", AgentSignalKind.Tool), now);
		var unseen = new HashSet<string>();
		var rows = board.OrderByUnseen(unseen);
		Assert.Same(rows, board.OrderByUnseen(unseen));
		Assert.Throws<NotSupportedException>(() => ((IList<AgentSession>)rows).Clear());
		Assert.Equal("b", rows[0].SessionId);
		var idle = rows[1];
		Assert.Equal("folder", idle.Project);
		unseen.Add(idle.Key);
		Assert.Same(idle, board.OrderByUnseen(unseen)[0]);
		Assert.Equal("b", rows[0].SessionId);
		idle.Agent = AgentKind.Claude;
		Assert.Equal("Claude:a", idle.Key);
		Assert.Same(rows[0], board.OrderByUnseen(unseen)[0]);
		idle.State = AgentState.Working;
		idle.LastEvent = now.AddSeconds(1);
		Assert.Same(idle, board.OrderByUnseen(unseen)[0]);
		Assert.Same(idle, board.Lead);
		var renamed = idle with { SessionId = "c", Folder = "/dir/名称///" };
		Assert.Equal(("Claude:c", "名称"), (renamed.Key, renamed.Project));
		Assert.Equal("folder", idle.Project);
		Assert.Equal("", (idle with { Folder = @"/\/" }).Project);
	}

	[Fact]
	public void FileFiltersMatchSuffixesIgnoringCaseButNotIntermediateExtensions()
	{
		foreach (var suffix in GrowingFileMonitor.SupportedExtensions)
		{
			Assert.True(GrowingFileMonitor.IsSupportedFile("dir/名称" + suffix.ToUpperInvariant()));
			Assert.False(GrowingFileMonitor.IsSupportedFile("movie" + suffix + ".tmp"));
		}
		foreach (var suffix in PartialFileMonitor.TempSuffixes)
		{
			Assert.True(PartialFileMonitor.HasTempSuffix(suffix));
			Assert.True(PartialFileMonitor.HasTempSuffix("dir/a" + suffix.ToUpperInvariant()));
			Assert.False(PartialFileMonitor.HasTempSuffix("a" + suffix + ".txt"));
		}
	}

	[Fact]
	public void DownloadScanKeepsHiddenAndGrowingFilesButSkipsFoldersAndFinalNames()
	{
		var scan = typeof(DownloadFolderWatcher).GetMethod("ScanPartialFiles", Static)!.CreateDelegate<Func<string, List<PartialFile>?>>();
		var directory = Directory.CreateTempSubdirectory("Glimbar-Scan-");
		try
		{
			directory.CreateSubdirectory("folder.download");
			string hidden = Path.Combine(directory.FullName, "archive.zip.CRDOWNLOAD");
			File.WriteAllBytes(hidden, [1,2,3]);
			File.SetAttributes(hidden, FileAttributes.Hidden);
			string name = Path.Combine(directory.FullName, "image.ABCD1234.png.part");
			File.WriteAllBytes(Path.Combine(directory.FullName, "image.png"), []);
			using var writer = new FileStream(name, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
			writer.WriteByte(1);
			writer.Flush();
			var files = scan(directory.FullName)!;
			Assert.Equal(2, files.Count);
			Assert.Contains(new PartialFile(hidden, 3), files);
			Assert.Contains(new PartialFile(name, 1, "image.png"), files);
			writer.WriteByte(2);
			writer.Flush();
			Assert.Contains(new PartialFile(name, 2, "image.png"), scan(directory.FullName)!);
		}
		finally { directory.Delete(recursive: true); }
	}

	[Fact]
	public void RatesSurviveReorderingCounterResetsAndAdapterChanges()
	{
		InterfaceCounters[] previous = [new(1, 6, true, false, true, 100, 10), new(2, 6, true, false, true, 100, 20)];
		InterfaceCounters[] current = [previous[1] with { Received = 50, Sent = 40 }, previous[0] with { Received = 120, Sent = 4 },
			previous[0] with { Luid = 3, Received = 200 }];
		Assert.Equal((10d, 10d), InterfaceRateSampler.CalculateBytesPerSecond(previous, current, 2));
		Assert.Equal((0d, 0d), InterfaceRateSampler.CalculateBytesPerSecond(previous, current, 5.1));
	}

	[Fact]
	public void GpuDiagnosticsObserveAdapterChangesOnlyAndSamplingCannotRestartAfterDisposal()
	{
		using var log = new ServiceLogCapture();
		using var stats = new SystemStatsReader();
		var publish = typeof(SystemStatsReader).GetMethod("LogAdapters", Instance)!.CreateDelegate<Action<IReadOnlyList<GpuAdapterLoad>>>(stats);
		GpuAdapterLoad[] loads = [new(15, 12, 0), new(1, 2, 0)];
		publish(loads);
		loads[0].Percent = 99;
		publish(loads);
		loads[1].Luid = 2;
		publish(loads);
		publish([]);
		publish([]);
		Assert.Collection(log.Messages, line => Assert.Contains("0xF, 0x1", line), line => Assert.Contains("0xF, 0x2", line),
			line => Assert.Contains("GPU load: adapters", line));
		stats.Dispose();
		stats.RequestSampleIfDue(0);
		Assert.Equal(-10d, typeof(SystemStatsReader).GetField("_lastPollAt", Instance)!.GetValue(stats));
	}

	[Fact]
	public async Task CurrencyPollsStopWhenDisabledOrEmptyIncludingAnAlreadyQueuedTick()
	{
		var clock = new ManualClock();
		var handler = new SiteHandler();
		using var rates = new CurrencyRateService(handler, clock);
		var timer = Assert.Single(clock.Timers);
		rates.SetEnabled(true);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		rates.Configure("USD: EUR");
		Assert.Equal(TimeSpan.FromHours(1), timer.Period);
		var first = rates.RefreshAsync();
		timer.Fire();
		rates.SetEnabled(false);
		await first.WaitAsync(TimeSpan.FromSeconds(3));
		timer.Fire();
		Assert.Equal("loading", rates.Snapshot.Note);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		rates.SetEnabled(true);
		Assert.Equal(TimeSpan.Zero, timer.Delay);
		rates.Configure("");
		timer.Fire();
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Period);
		Assert.Single(handler.Requests);
	}

	[Fact]
	public async Task TickerStopsWhenHiddenButKeepsExplicitAlertsAndHonoursSessionLocks()
	{
		var clock = new ManualClock();
		var handler = new SiteHandler();
		using var ticker = new PriceTicker(handler, clock);
		var timer = Assert.Single(clock.Timers);
		ticker.ConfigureSymbolsAndAlerts("BTC");
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		await ticker.RefreshQuotesAsync();
		Assert.Empty(handler.Requests);
		ticker.SetWidgetPanelVisible(true);
		Assert.Equal(TimeSpan.Zero, timer.Delay);
		ticker.SetWidgetPanelVisible(false);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		ticker.ConfigureSymbolsAndAlerts("BTC>100");
		Assert.Equal(TimeSpan.Zero, timer.Delay);
		ticker.SetSessionInactive(true);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		ticker.SetSessionInactive(false);
		var alerts = new List<string>();
		ticker.AlertTriggered += alerts.Add;
		var poll = ticker.RefreshQuotesAsync();
		await ticker.RefreshQuotesAsync();
		Assert.Single(handler.Requests);
		handler.First.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("""{"bitcoin":{"usd":120}}""")
		});
		await poll;
		Assert.Single(alerts);
		Assert.Equal(120, Assert.Single(ticker.GetQuotes()).Price);
		Assert.InRange(timer.Delay.TotalSeconds, 115, 120);
		ticker.ConfigureSymbolsAndAlerts("BTC");
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
	}

	[Fact]
	public async Task TickerCancellationDiscardsLateWorkEvenWhenTheSameSymbolReturns()
	{
		var clock = new ManualClock();
		var handler = new SiteHandler();
		using var ticker = new PriceTicker(handler, clock);
		ticker.SetWidgetPanelVisible(true);
		ticker.ConfigureSymbolsAndAlerts("MSFT, OTHER");
		var poll = ticker.RefreshQuotesAsync();
		ticker.ConfigureSymbolsAndAlerts("");
		ticker.ConfigureSymbolsAndAlerts("MSFT, OTHER");
		await poll.WaitAsync(TimeSpan.FromSeconds(3));
		Assert.Single(handler.Requests);
		Assert.Empty(ticker.GetStatusMessage());
		Assert.Empty(ticker.GetQuotes());
		Assert.Equal(TimeSpan.Zero, Assert.Single(clock.Timers).Delay);
	}

	[Fact]
	public async Task WebsiteEditsDuringChecksProbeOnlyNewSitesAndResumeTheMinuteTimer()
	{
		var clock = new ManualClock();
		var handler = new SiteHandler();
		using var service = new WebsiteWidgetService(handler, clock);
		var timer = Assert.Single(clock.Timers);
		var original = new Uri("https://first.invalid");
		var added = new Uri("https://added.invalid");
		service.SetEnabled(true);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Delay);
		service.SetSites([original]);
		var check = service.CheckSitesAsync();
		await service.CheckSitesAsync();
		service.SetSites([]);
		service.SetSites([added, original]);
		handler.First.SetResult(new HttpResponseMessage(HttpStatusCode.OK));
		await check.WaitAsync(TimeSpan.FromSeconds(3));
		Assert.Equal(["HEAD first.invalid", "HEAD added.invalid", "GET added.invalid"], handler.Requests);
		Assert.Equal(TimeSpan.FromMinutes(1), timer.Period);
		Assert.Equal([added, original], service.GetSiteStatuses().Select(s => s.Site));
		Assert.All(service.GetSiteStatuses(), site => Assert.True(Assert.Single(site.Checks).Up));
		service.SetSites([]);
		Assert.Equal(Timeout.InfiniteTimeSpan, timer.Period);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task WebsiteResultsDoNotArriveAfterShutdownOrReactivation(bool dispose)
	{
		var clock = new ManualClock();
		var handler = new SiteHandler();
		using var service = new WebsiteWidgetService(handler, clock);
		service.SetSites([new Uri("https://first.invalid")]);
		service.SetEnabled(true);
		int changes = 0;
		service.SitesChanged += () => changes++;
		var pending = service.CheckSitesAsync();
		if (dispose) service.Dispose();
		else service.SetEnabled(false);
		service.SetEnabled(true);
		handler.First.SetResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
		await pending.WaitAsync(TimeSpan.FromSeconds(3));
		Assert.Empty(Assert.Single(service.GetSiteStatuses()).Checks);
		Assert.Equal(0, changes);
		var timer = Assert.Single(clock.Timers);
		if (dispose)
		{
			timer.Fire();
			Assert.True(timer.Disposed);
			Assert.Single(handler.Requests);
		}
		else Assert.Equal(TimeSpan.Zero, timer.Delay);
	}

	private sealed class SiteHandler : HttpMessageHandler
	{
		public List<string> Requests { get; } = [];
		public TaskCompletionSource<HttpResponseMessage> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add($"{request.Method} {request.RequestUri!.Host}");
			if (Requests.Count == 1) return First.Task.WaitAsync(cancellationToken);
			return Task.FromResult(new HttpResponseMessage(request.Method == HttpMethod.Head
				? HttpStatusCode.MethodNotAllowed : HttpStatusCode.OK));
		}
	}

	private sealed class ManualClock : TimeProvider
	{
		public List<ManualTimer> Timers { get; } = [];
		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var timer = new ManualTimer(() => callback(state));
			timer.Change(dueTime, period);
			Timers.Add(timer);
			return timer;
		}
	}

	private sealed class ManualTimer(Action tick) : ITimer
	{
		public TimeSpan Delay, Period;
		public bool Disposed;
		public int Changes;
		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			Assert.False(Disposed);
			Changes++;
			(Delay, Period) = (dueTime, period);
			return true;
		}
		public void Fire() => tick();
		public void Dispose() => Disposed = true;
		public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
	}
}
