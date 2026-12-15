using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class NoticeQueueTests
{
	private static NotificationItem Item(uint id, SKImage? icon = null) =>
		new(id, "Mail", "", "Inbox", $"Message {id}", icon);

	[Fact]
	public void NewestFirst_ClipsAt24AndPreservesEarlierFrame()
	{
		var queue = new NoticeQueue();
		for (uint id = 1; id <= 24; id++)
			queue.Enqueue(Item(id));

		var previous = queue.Snapshot;
		queue.Enqueue(Item(25));

		Assert.Equal(Enumerable.Range(2, 24).Reverse(), queue.Snapshot.Select(e => (int)e.Item.Id));
		Assert.Equal(Enumerable.Range(1, 24).Reverse(), previous.Select(e => (int)e.Item.Id));
		Assert.Throws<NotSupportedException>(() => ((IList<NoticeEntry>)previous).RemoveAt(0));
	}

	[Fact]
	public void ListenersSeePublishedSnapshotAndAnAlreadyRemovedEntryIsIgnored()
	{
		var queue = new NoticeQueue();
		var events = new List<string>();
		queue.NoticeEnqueued += () => events.Add($"added {queue.Snapshot[0].Item.Id}");
		queue.Changed += () => events.Add($"count {queue.Snapshot.Count}");
		queue.Enqueue(Item(3), () => events.Add("opened"));
		var entry = Assert.Single(queue.Snapshot);
		entry.Action!();
		queue.Remove(entry);
		queue.Remove(entry);
		queue.Enqueue(Item(4));
		queue.Clear();
		Assert.Equal(["added 3", "count 1", "opened", "count 0", "added 4", "count 1", "count 0"], events);
	}

	[Fact]
	public void EqualRowsStillBelongToDifferentFrames()
	{
		var queue = new NoticeQueue();
		queue.Enqueue(Item(1));
		var row = Assert.Single(queue.Snapshot);
		queue.Remove(row with { });
		Assert.Same(row, Assert.Single(queue.Snapshot));
		queue.Remove(row);
		Assert.Empty(queue.Snapshot);
	}

	[Fact]
	public void DuplicateNotificationsCanShareAnIconUntilBothRowsAreGone()
	{
		using var bitmap = new SKBitmap(2, 2);
		using var icon = SKImage.FromBitmap(bitmap);
		var queue = new NoticeQueue();
		queue.Enqueue(Item(1, icon));
		queue.Enqueue(Item(1, icon));
		var newest = queue.Snapshot[0];
		queue.Remove(queue.Snapshot[1]);
		queue.DisposeRetiredIcons(_ => false);
		Assert.Same(newest, Assert.Single(queue.Snapshot));
		Assert.NotEqual(IntPtr.Zero, icon.Handle);
		queue.Clear();
		queue.DisposeRetiredIcons(_ => false);
		Assert.Equal(IntPtr.Zero, icon.Handle);
	}

	[Fact]
	public void RemovedIconLivesUntilTheHudReleasesIt()
	{
		using var bitmap = new SKBitmap(2, 2);
		using var icon = SKImage.FromBitmap(bitmap);
		var queue = new NoticeQueue();
		queue.Enqueue(Item(1, icon));
		queue.Clear();
		queue.DisposeRetiredIcons(candidate => candidate == icon);
		Assert.NotEqual(IntPtr.Zero, icon.Handle);
		queue.DisposeRetiredIcons(_ => false);
		Assert.Equal(IntPtr.Zero, icon.Handle);
		queue.DisposeRetiredIcons(_ => throw new InvalidOperationException("Icon released twice"));
	}
}
