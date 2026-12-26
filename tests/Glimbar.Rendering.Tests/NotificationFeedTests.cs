using System.Diagnostics;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Glimbar.Platform;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class NotificationFeedTests
{
	[Fact]
	public void IdenticalPollReusesSortedSnapshotButSameIdEditsAndRetractionsAreApplied()
	{
		var batch = new SystemNotificationBatch();
		IReadOnlyList<SystemNotificationRecord> Read(IReadOnlyList<SystemNotificationRecord>? previous,
			string body, bool reversed = false, bool omitFirst = false)
		{
			batch.Begin(previous);
			if (!omitFirst && !reversed) AddFirst();
			batch.BeginText();
			batch.AddLine(" Title ");
			batch.AddLine("Title");
			batch.AddLine(null);
			batch.AddLine("  ");
			batch.AddLine("First line");
			batch.AddLine(body);
			batch.Add(2, 100, "Mail", "Mail", "Package");
			if (!omitFirst && reversed) AddFirst();
			var result = batch.Complete(previous);
			batch.Clear();
			return result;
		}
		void AddFirst()
		{
			batch.BeginText();
			batch.AddLine("Other");
			batch.Add(1, 100, "Chat", "Chat", "");
		}

		var first = Read(null, "old", reversed: true);
		Assert.Equal(1u, first[0].Id);
		Assert.Equal("First line\nold", first[1].Body);
		Assert.Same(first, Read(first, "old"));
		var changed = Read(first, "new");
		Assert.Same(first[0], changed[0]);
		Assert.Equal("First line\nnew", changed[1].Body);
		Assert.Equal(first[1].SourceKey, changed[1].SourceKey);
		Assert.Same(changed[1], Assert.Single(Read(changed, "new", omitFirst: true)));
	}

	[Fact]
	public async Task MirrorAndBellSharePollAndRevocationDropsEvenAnInFlightResult()
	{
		SystemNotificationRecord[] records = [new(1, 100, "test/Mail", "Mail", "Title", "Body")];
		var pending = new TaskCompletionSource<SystemNotificationRead>(TaskCreationOptions.RunContinuationsAsynchronously);
		int reads = 0;
		var feed = new SystemNotificationFeed(previous => Interlocked.Increment(ref reads) switch
		{
			1 => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, records)),
			2 => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [records[0] with { Body = "Edited" }])),
			3 => pending.Task,
			_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Denied))
		});
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { WindowsNotificationMirror = true, TaskbarFlashAlerts = false }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notifications = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		notifications.ProcessHudQueue();
		notifications.RequestWindowsNotificationPoll();
		await Until(() => feed.RequestPoll(0).Polls == 1);
		notifications.ProcessHudQueue();
		Assert.Equal(1, reads);
		Assert.Equal(1, notifications.WindowsNotificationCount);
		Assert.Equal(100, notifications.WindowsNotificationNewestTicks);
		Assert.Empty(notifications.Queue.Snapshot);
		await Until(() => feed.RequestPoll(2).Polls == 2);
		notifications.ProcessHudQueue();
		Assert.Equal("Edited", Assert.Single(notifications.Queue.Snapshot).Item.Body);
		Assert.Equal("Edited", Assert.Single(notifications.WindowsNotificationRecords).Body);
		store.Current.WindowsNotificationHideBody = true;
		notifications.ProcessHudQueue();
		Assert.Empty(Assert.Single(notifications.Queue.Snapshot).Item.Body);
		feed.RequestPoll(4);
		await Until(() => Volatile.Read(ref reads) == 3);
		feed.SetAccess(SystemNotificationAccessStatus.Denied);
		notifications.ProcessHudQueue();
		Assert.Empty(notifications.WindowsNotificationRecords);
		Assert.Empty(notifications.Queue.Snapshot);
		Assert.Equal(0, notifications.WindowsNotificationNewestTicks);
		pending.SetResult(new(SystemNotificationAccessStatus.Allowed, records));
		await Until(() => feed.RequestPoll(4).Polls >= 3);
		notifications.ProcessHudQueue();
		Assert.Equal(SystemNotificationAccessStatus.Denied, notifications.WindowsNotificationAccessStatus);
		Assert.Equal(0, notifications.WindowsNotificationCount);
	}

	[Fact]
	public async Task NotificationStoreSignalReadsWinRtSnapshotRatherThanTheFile()
	{
		var folder = System.IO.Directory.CreateTempSubdirectory();
		try
		{
			SystemNotificationRecord[] records = [new(7, 1, "Chat", "Chat", "Title", "Body")];
			using var feed = new SystemNotificationFeed(previous => Task.FromResult(new SystemNotificationRead(
				SystemNotificationAccessStatus.Allowed, previous is null ? [] : records)),
				(changed, failed) => SystemNotificationEvents.WatchStore(folder.FullName, changed, failed));
			feed.SetEventsEnabled(true);
			await Until(() => feed.RequestPoll(0).Polls == 1);
			using (System.IO.File.Create(System.IO.Path.Combine(folder.FullName, "wpndatabase.db-wal"))) { }
			await Until(() => feed.RequestPoll(0).Version == 2);
			Assert.Same(records, feed.RequestPoll(0).Records);
		}
		finally { folder.Delete(recursive: true); }
	}

	[Fact]
	public async Task OnlyEventConfirmedChangesExtendSafetyChecksAndMissedChangesRestoreFallback()
	{
		Action signal = null!, failed = null!;
		int reads = 0, wakes = 0, stops = 0;
		SystemNotificationRecord[] first = [new(1, 1, "Mail", "Mail", "One", "Body")];
		SystemNotificationRecord[] second = [first[0] with { Body = "Edited" }];
		using var feed = new SystemNotificationFeed(previous =>
		{
			int read = Interlocked.Increment(ref reads);
			return Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed,
				read < 3 ? first : read < 5 ? second : first));
		}, (changed, lost) =>
		{
			signal = changed;
			failed = lost;
			return () => stops++;
		});
		feed.Changed += () => Interlocked.Increment(ref wakes);
		feed.SetEventsEnabled(true);
		feed.RequestPoll(0);
		await Until(() => Volatile.Read(ref wakes) == 1);
		await Until(() => feed.RequestPoll(2).Polls == 2); // Subscribed but not yet proven.
		signal();
		await Until(() => Volatile.Read(ref wakes) == 2);
		signal(); // Duplicate hint, identical snapshot.
		await Until(() => feed.RequestPoll(2).Polls == 4);
		Assert.Equal(2, feed.RequestPoll(4).Version);
		Assert.Equal(2, wakes);
		double due = 2 + SystemNotificationFeed.WatchdogSeconds;
		await Until(() => feed.RequestPoll(due).Polls >= 5);
		Assert.Equal(3, feed.RequestPoll(due).Version);
		await Until(() => feed.RequestPoll(due + 2).Polls >= 6);
		failed();
		Assert.Equal(1, stops);
		await Until(() => feed.RequestPoll(due + 2).Polls == 7);
		Assert.Equal(7, reads);
	}

	[Fact]
	public async Task EventBurstsAndForcedFlashReadsShareOneFollowUpAndStopOnRevocation()
	{
		Action signal = null!;
		int reads = 0, stops = 0;
		var pending = new TaskCompletionSource<SystemNotificationRead>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var feed = new SystemNotificationFeed(previous => Interlocked.Increment(ref reads) == 2 ? pending.Task
			: Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, previous ?? [])),
			(changed, _) => { signal = changed; return () => stops++; });
		feed.SetEventsEnabled(true);
		await Until(() => feed.RequestPoll(0).Polls == 1);
		signal();
		await Until(() => Volatile.Read(ref reads) == 2);
		for (int i = 0; i < 20; i++) signal();
		Assert.Equal(3, feed.RequestFreshPoll(0));
		pending.SetResult(new(SystemNotificationAccessStatus.Allowed, [new(7, 1, "Chat", "Chat", "Title", "Message")]));
		await Until(() => feed.RequestPoll(0).Polls == 3);
		Assert.Equal(2, feed.RequestPoll(0).Version);
		feed.SetAccess(SystemNotificationAccessStatus.Denied);
		signal();
		feed.Dispose();
		Assert.Equal(1, stops);
		Assert.Equal(3, reads);
		Assert.Null(feed.RequestPoll(5).Records);
	}

	[Fact]
	public async Task UnsupportedEventsKeepPollingWithoutRetryingSubscriptionOnEveryRead()
	{
		int attempts = 0;
		using var feed = new SystemNotificationFeed(previous => Task.FromResult(
			new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, previous ?? [])), (_, _) =>
		{
			attempts++;
			throw new System.Runtime.InteropServices.COMException("Unsupported", unchecked((int)0x80070490));
		});
		feed.SetEventsEnabled(true);
		await Until(() => feed.RequestPoll(0).Polls == 1);
		await Until(() => feed.RequestPoll(2).Polls == 2);
		Assert.Equal(1, attempts);
		feed.SetEventsEnabled(false);
		await Until(() => feed.RequestPoll(2).Polls == 3);
		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task ForcedFlashReadsCoalesceBehindRegularPollAndAllowedTimeoutPreservesLastSnapshot()
	{
		var pending = new TaskCompletionSource<SystemNotificationRead>(TaskCreationOptions.RunContinuationsAsynchronously);
		int reads = 0;
		var feed = new SystemNotificationFeed(previous => Interlocked.Increment(ref reads) switch
		{
			1 => pending.Task,
			2 => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed)),
			_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Denied))
		});
		feed.RequestPoll(0);
		Assert.Equal(2, feed.RequestFreshPoll(0.1));
		Assert.Equal(2, feed.RequestFreshPoll(0.2));
		pending.SetResult(new(SystemNotificationAccessStatus.Allowed, [new(1, 20, "QQ", "QQ", "Message", "Body")]));
		await Until(() => feed.RequestPoll(2).Polls == 2);
		var current = feed.RequestPoll(2);
		Assert.Equal(1, current.Version);
		Assert.Equal(1, current.SnapshotPoll);
		Assert.Equal("QQ", Assert.Single(current.Records!).AppName);
		Assert.Equal(2, reads);
		await Until(() => feed.RequestPoll(2.2).Polls == 3);
		Assert.Null(feed.RequestPoll(2.2).Records);
	}

	private static async Task Until(Func<bool> condition)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		while (!condition()) await Task.Delay(5, timeout.Token);
	}

	[Fact]
	public void CachedActionsAllocateNothingAndInvalidateOnReadSnoozeAndReplacement()
	{
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notifications = new NotificationCoordinator(store, clock, 1, 2, [], hud);
		var item = new NotificationItem(1, "Chat", "Chat", "Title", "Body", null) { SourceKey = "k" };
		notifications.Enqueue(item);
		var entry = Assert.Single(notifications.UpdatePanelNotices());
		entry.Actions!.Single(action => action.Id == "read").Invoke();
		Assert.True(Assert.Single(notifications.UpdatePanelNotices()).Read);
		Assert.DoesNotContain(entry.Actions!, action => action.Id == "read");
		bool opened = false;
		notifications.Enqueue(item with { Body = "Edited" }, () => opened = true);
		Assert.Same(entry, Assert.Single(notifications.UpdatePanelNotices()));
		entry.Actions!.Single(action => action.Id == "open").Invoke();
		Assert.True(opened);
		notifications.Enqueue(new NotificationItem(2, "Mail", "Mail", "Title", "Body", null));
		entry.Actions!.Single(action => action.Id == "snooze").Invoke();
		Assert.Equal(2u, Assert.Single(notifications.UpdatePanelNotices()).Item.Id);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 128; i++) notifications.UpdatePanelNotices();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		notifications.Clear();
		Assert.Empty(notifications.UpdatePanelNotices());
	}

	[Fact]
	public void UnchangedFramesSkipAgentFilteringButSettingsAndNewVersionsStillApply()
	{
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { AgentsEnabled = false }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notifications = new NotificationCoordinator(store, clock, 1, 2, [], hud);
		SystemNotificationRecord[] records = [new(1, 10, "OpenAI.Codex_test!App", "Codex", "Done", "Task"),
			new(2, 20, "Mail", "Mail", "Message", "Body")];
		int changes = 0;
		notifications.WindowsNotificationsChanged += () => changes++;
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		Assert.Equal(2, notifications.WindowsNotificationCount);
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 32; i++) notifications.ApplyWindowsFeed(records, 1, mirror: true);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.Equal(0, allocated);
		Assert.Equal(1, changes);
		store.Current.WindowsNotificationBlockedApps = ["mail"];
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		Assert.Equal(records[0], Assert.Single(notifications.WindowsNotificationRecords));
		notifications.ApplyWindowsFeed([], 2, mirror: true);
		Assert.Empty(notifications.WindowsNotificationRecords);
		Assert.Equal(3, changes);
	}
}
