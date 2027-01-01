using System.IO;
using System.Text.Json;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Notifications;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TakeoverNotificationHistoryStoreTests : IDisposable
{
	private readonly string _directory = Path.Combine(Path.GetTempPath(), "Glimbar-History-" + Guid.NewGuid().ToString("N"));
	private string HistoryPath => Path.Combine(_directory, "nested", "notification-history.dat");
	private static SystemNotificationRecord Toast(uint id, DateTimeOffset? at = null) => new(id,
		(at ?? DateTimeOffset.UtcNow.AddMinutes(-1)).UtcTicks, "test/Mail", "Mail", "Private title", "Private body", "Package", "mail.exe");

	[Fact]
	public async Task PersistsOnlyDpapiCiphertextAndRestoresAllFieldsAfterReopen()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.Empty(store.Load());
		var before = store.Snapshot;
		var record = Toast(1);
		Assert.True(await store.SaveAsync([record]));
		await store.FlushAsync();
		Assert.NotSame(before, store.Snapshot);
		Assert.Empty(before);
		Assert.Equal(record, Assert.Single(store.Snapshot));
		string encrypted = File.ReadAllText(HistoryPath);
		Assert.StartsWith("dpapi:", encrypted);
		Assert.DoesNotContain(record.Title, encrypted);
		Assert.DoesNotContain(record.Body, encrypted);
		Assert.DoesNotContain(record.AppUserModelId, encrypted);
		Assert.Equal(record, Assert.Single(JsonSerializer.Deserialize<SystemNotificationRecord[]>(DpapiStringProtector.Unprotect(encrypted))!));
		Assert.Equal(record, Assert.Single(new TakeoverNotificationHistoryStore(HistoryPath).Load()));
		Assert.Single(Directory.GetFiles(Path.GetDirectoryName(HistoryPath)!));
	}

	[Fact]
	public void KeepRecentFiltersSevenDayWindowAndInvalidRecordsThenDeduplicatesAndSorts()
	{
		var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.FromHours(8));
		var newest = Toast(1, now);
		var boundary = Toast(2, now.AddDays(-7));
		var invalid = Toast(3, now.AddDays(-1));
		SystemNotificationRecord[] records = [boundary, newest, newest with { Body = "Older duplicate" },
			Toast(4, now.AddDays(-7).AddTicks(-1)), Toast(5, now.AddTicks(1)),
			invalid with { AppUserModelId = " " }, invalid with { Title = " ", Body = "" },
			invalid with { CreationTimeUtcTicks = long.MaxValue }, null!];
		Assert.Equal([newest, boundary], TakeoverNotificationHistoryStore.KeepRecent(records, now));
	}

	[Fact]
	public async Task SaveAndLoadApplyCapacityAndRetention()
	{
		var now = DateTimeOffset.UtcNow.AddMinutes(-1);
		var records = Enumerable.Range(1, 130).Select(id => Toast((uint)id, now.AddSeconds(-id))).ToArray();
		SystemNotificationRecord[] expected = [.. records.Take(TakeoverNotificationHistoryStore.Capacity)];
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await store.SaveAsync([Toast(999, now.AddDays(-8)), .. records.Reverse(), records[0]]));
		Assert.Equal(expected, store.Snapshot);
		Assert.Equal(expected, new TakeoverNotificationHistoryStore(HistoryPath).Load());
		WriteEncrypted(JsonSerializer.Serialize(new[] { Toast(999, now.AddDays(-8)) }.Concat(records.Reverse())));
		Assert.Equal(expected, new TakeoverNotificationHistoryStore(HistoryPath).Load());
	}

	[Fact]
	public async Task SavesCopyCallerInputAndQueuedReplacementAndDeletionStayInOrder()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		var first = Toast(1);
		var second = Toast(2);
		var input = new List<SystemNotificationRecord> { first };
		Task<bool> saveCopy = store.SaveAsync(input);
		input.Clear();
		Assert.True(await saveCopy);
		Assert.Equal(first, Assert.Single(new TakeoverNotificationHistoryStore(HistoryPath).Load()));
		Task<bool>[] pending = [store.SaveAsync([first, second]), store.SaveAsync([]), store.SaveAsync([second])];
		await store.FlushAsync();
		Assert.All(pending, task => Assert.True(task.IsCompletedSuccessfully));
		Assert.All(await Task.WhenAll(pending), Assert.True);
		Assert.Equal(second, Assert.Single(new TakeoverNotificationHistoryStore(HistoryPath).Load()));
		Assert.True(await store.SaveAsync([]));
		Assert.Empty(new TakeoverNotificationHistoryStore(HistoryPath).Load());
	}

	[Fact]
	public async Task UpsertsAndDeletesUseLatestSuccessfulSnapshotWithoutResurrectingRemovedRecords()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		var first = Toast(1);
		var second = Toast(2);
		var third = Toast(3);
		var changed = second with { Body = "Edited" };
		Task<bool>[] pending = [store.UpsertAsync(first), store.UpsertAsync(second),
			store.RemoveAsync([first.SourceKey]), store.UpsertAsync(third), store.UpsertAsync(changed),
			store.RemoveAsync([third.SourceKey])];
		await store.FlushAsync();
		Assert.All(pending, task => Assert.True(task.IsCompletedSuccessfully));
		Assert.All(await Task.WhenAll(pending), Assert.True);
		Assert.Equal(changed, Assert.Single(store.Snapshot));
		Assert.Equal(changed, Assert.Single(new TakeoverNotificationHistoryStore(HistoryPath).Load()));
		var reopened = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await reopened.RemoveAsync([changed.SourceKey]));
		Assert.Empty(new TakeoverNotificationHistoryStore(HistoryPath).Load());
	}

	[Fact]
	public async Task LoadInitializesBaselineOnlyOnceAndReturnsDefensiveCopy()
	{
		var record = Toast(1);
		WriteEncrypted(JsonSerializer.Serialize(new[] { record }));
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		var loaded = store.Load();
		var baseline = store.Snapshot;
		loaded[0] = Toast(2);
		WriteEncrypted(JsonSerializer.Serialize(new[] { Toast(2) }));
		Assert.Equal(record, Assert.Single(store.Load()));
		Assert.Same(baseline, store.Snapshot);
		Assert.True(await store.UpsertAsync(record with { Body = "Updated" }));
		Assert.Equal("Updated", Assert.Single(new TakeoverNotificationHistoryStore(HistoryPath).Load()).Body);
	}

	[Theory]
	[InlineData("plaintext")]
	[InlineData("dpapi")]
	[InlineData("decrypt")]
	[InlineData("json")]
	[InlineData("null")]
	[InlineData("shape")]
	[InlineData("empty")]
	public async Task CorruptHistoryFailsClosedAndCannotBeOverwrittenEvenByEmptySave(string corruption)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
		File.WriteAllText(HistoryPath, corruption switch
		{
			"plaintext" => JsonSerializer.Serialize(new[] { Toast(1) }),
			"dpapi" => "dpapi:not-base64",
			"decrypt" => "dpapi:" + Convert.ToBase64String([1, 2, 3]),
			"json" => DpapiStringProtector.Protect("[broken"),
			"null" => DpapiStringProtector.Protect("null"),
			"shape" => DpapiStringProtector.Protect("{}"),
			_ => ""
		});
		byte[] original = File.ReadAllBytes(HistoryPath);
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.Empty(store.Load());
		var baseline = store.Snapshot;
		Assert.False(await store.SaveAsync([]));
		Assert.False(await store.UpsertAsync(Toast(2)));
		Assert.False(await store.RemoveAsync([]));
		await store.FlushAsync();
		Assert.Same(baseline, store.Snapshot);
		Assert.Equal(original, File.ReadAllBytes(HistoryPath));
	}

	[Fact]
	public async Task SaveWithoutExplicitLoadStillRefusesCorruptHistory()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
		File.WriteAllText(HistoryPath, "Damaged history");
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.False(await store.UpsertAsync(Toast(1)));
		Assert.Equal("Damaged history", File.ReadAllText(HistoryPath));
	}

	[Fact]
	public async Task OversizedFileIsPreservedAndWriteBlocked()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
		using (var stream = File.Create(HistoryPath)) stream.SetLength(8 * 1024 * 1024 + 1);
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.Empty(store.Load());
		Assert.False(await store.SaveAsync([]));
		Assert.Equal(8 * 1024 * 1024 + 1, new FileInfo(HistoryPath).Length);
	}

	[Fact]
	public async Task ReadFailureBlocksWritesForThisInstanceEvenAfterFileUnlocks()
	{
		var record = Toast(1);
		WriteEncrypted(JsonSerializer.Serialize(new[] { record }));
		byte[] original = File.ReadAllBytes(HistoryPath);
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		using (File.Open(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Empty(store.Load());
		Assert.False(await store.SaveAsync([]));
		Assert.Equal(original, File.ReadAllBytes(HistoryPath));
	}

	[Fact]
	public async Task FailedWritesPreserveDiskAndBaselineAndLaterOperationsUseOnlySuccessfulState()
	{
		var original = Toast(1);
		var refused = Toast(2);
		var accepted = Toast(3);
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await store.UpsertAsync(original));
		var baseline = store.Snapshot;
		byte[] bytes = File.ReadAllBytes(HistoryPath);
		using (File.Open(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			Assert.False(await store.UpsertAsync(refused));
			Assert.False(await store.RemoveAsync([original.SourceKey]));
			Assert.False(await store.SaveAsync([]));
			Assert.Same(baseline, store.Snapshot);
			Assert.Equal(bytes, File.ReadAllBytes(HistoryPath));
		}
		Assert.Single(Directory.GetFiles(Path.GetDirectoryName(HistoryPath)!));
		Assert.True(await store.UpsertAsync(accepted));
		Assert.Equal(new[] { original.SourceKey, accepted.SourceKey }.Order(), store.Snapshot.Select(record => record.SourceKey).Order());
		Assert.Equal(store.Snapshot, new TakeoverNotificationHistoryStore(HistoryPath).Load());
	}

	[Fact]
	public async Task OversizedSaveFailsWithoutAdvancingSnapshotOrChangingFile()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await store.UpsertAsync(Toast(1)));
		var baseline = store.Snapshot;
		byte[] original = File.ReadAllBytes(HistoryPath);
		Assert.False(await store.UpsertAsync(Toast(2) with { Body = new string('x', 8 * 1024 * 1024) }));
		Assert.Same(baseline, store.Snapshot);
		Assert.Equal(original, File.ReadAllBytes(HistoryPath));
	}

	[Fact]
	public async Task EmptyPruneKeepsSnapshotIdentityAndDoesNotRewriteUnchangedHistory()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await store.UpsertAsync(Toast(1)));
		var baseline = store.Snapshot;
		byte[] original = File.ReadAllBytes(HistoryPath);
		using (File.Open(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
			Assert.True(await store.RemoveAsync([]));
		Assert.Same(baseline, store.Snapshot);
		Assert.Equal(original, File.ReadAllBytes(HistoryPath));
	}

	[Fact]
	public async Task RemovingAnUnknownRecordDoesNotCreateAHistoryFile()
	{
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.True(await store.RemoveAsync(["unknown"]));
		Assert.False(File.Exists(HistoryPath));
	}

	[Fact]
	public async Task StartupPruningAlsoRemovesExpiredContentFromDisk()
	{
		WriteEncrypted(JsonSerializer.Serialize(new[] { Toast(1, DateTimeOffset.UtcNow.AddDays(-8)) }));
		var store = new TakeoverNotificationHistoryStore(HistoryPath);
		Assert.Empty(store.Load());
		Assert.True(await store.RemoveAsync([]));
		Assert.Equal("[]", DpapiStringProtector.Unprotect(File.ReadAllText(HistoryPath)));
	}

	private void WriteEncrypted(string json)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
		File.WriteAllText(HistoryPath, DpapiStringProtector.Protect(json));
	}

	public void Dispose()
	{
		if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
	}
}
