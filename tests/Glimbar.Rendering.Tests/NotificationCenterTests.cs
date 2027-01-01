using System.Diagnostics;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Tests;

public sealed class NotificationCenterTests
{
	[Fact]
	public void BadgeSnapshotIncludesLocalAndWindowsOnceAndKeepsReadHistory()
	{
		using var fixture = new Fixture();
		var notices = fixture.Notices;
		notices.ApplyWindowsFeed([], 0, true);
		var toast = new SystemNotificationRecord(1, DateTimeOffset.UtcNow.AddMinutes(-1).UtcTicks, "Mail", "Mail", "Title", "Body");
		notices.ApplyWindowsFeed([toast], 1, true);
		notices.Enqueue(new(2, "Agent", "Agent", "Finished", "Done", null));
		var entries = notices.CenterEntries;
		Assert.Equal(2, entries.Count);
		Assert.NotNull(entries[0].Local);
		Assert.Equal(toast, entries[1].Toast);
		Assert.Equal(2, notices.Queue.Snapshot.Count);
		Assert.Same(entries, notices.CenterEntries);
		entries[0].Local!.Read = true;
		notices.Queue.Refresh();
		Assert.Equal(2, notices.CenterEntries.Count);
		notices.RemoveNotice(entries[0].Local!);
		Assert.Equal(toast, Assert.Single(notices.CenterEntries).Toast);
	}

	[Fact]
	public void SharedHistoryIsBoundedSortedAndUnchangedReadsAllocateNothing()
	{
		using var fixture = new Fixture();
		var notices = fixture.Notices;
		var now = DateTimeOffset.UtcNow;
		var records = Enumerable.Range(1, 150).Select(id => new SystemNotificationRecord((uint)id, now.AddMinutes(-id).UtcTicks, "Mail", "Mail", "Title", "Body")).ToArray();
		notices.ApplyWindowsFeed(records, 1, false);
		notices.Enqueue(new(1, "Agent", "Agent", "Finished", "Done", null));
		var entries = notices.CenterEntries;
		Assert.Equal(NotificationCoordinator.CenterCapacity, entries.Count);
		Assert.NotNull(entries[0].Local);
		Assert.Equal(99u, entries[^1].Toast!.Id);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 128; i++) _ = notices.CenterEntries;
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	private sealed class Fixture : IDisposable
	{
		private readonly RuntimeSettingsStore _settings = new(new AppSettings { AgentsEnabled = false }, () => throw new InvalidOperationException());
		private readonly HudCoordinator _hud;
		internal NotificationCoordinator Notices { get; }
		internal Fixture()
		{
			var clock = new Stopwatch();
			_hud = new(_settings, clock, _ => { });
			Notices = new(_settings, clock, 1, 2, [], _hud);
		}
		public void Dispose() { Notices.Dispose(); _hud.Dispose(); _settings.Dispose(); }
	}
}
