using System.Collections.Concurrent;
using System.IO;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class ClipboardHistoryStoreTests
{
	[Fact]
	public void CoalescedSettingsRetainTheClearRequestAndOnlyApplyEditedFields()
	{
		var root = Directory.CreateTempSubdirectory("Glimbar-Clipboard-Batch-");
		try
		{
			using (var initial = new ClipboardHistoryStore(null, root.FullName))
				Assert.True(initial.AddTextEntry("before", initial.CaptureGeneration));
			using (var store = new ClipboardHistoryStore(null, root.FullName))
			{
				store.Load();
				Assert.Single(store.Entries);
				int generation = store.CaptureGeneration;
				var edits = new ConcurrentQueue<Func<AppSettings, AppSettings>>();
				edits.Enqueue(current => current with { ClipboardEnabled = false });
				edits.Enqueue(current => current with { Language = "zh-Hans" });
				edits.Enqueue(current => current with { ClipboardEnabled = true });
				var original = new AppSettings { LastPanel = "Widgets", NoteText = "keep" };
				var result = Assert.IsType<AppSettings>(IslandController.DrainSettingsEdits(original, edits, store));
				Assert.True(result.ClipboardEnabled);
				Assert.Equal(("zh-Hans", "Widgets", "keep"), (result.Language, result.LastPanel, result.NoteText));
				store.SetCaptureEnabled(result.ClipboardEnabled);
				Assert.False(store.AddTextEntry("late", generation));
				Assert.Empty(store.Entries);
				Assert.Null(IslandController.DrainSettingsEdits(result, edits, store));
			}
			using var reopened = new ClipboardHistoryStore(null, root.FullName);
			reopened.Load();
			Assert.Empty(reopened.Entries);
		}
		finally { root.Delete(recursive: true); }
	}

	[Fact]
	public void DisableInvalidatesAllCaptureKindsEvenAfterReenableAndReload()
	{
		var root = Directory.CreateTempSubdirectory("Glimbar-Clipboard-");
		try
		{
			string? copied = null;
			using (var initial = new ClipboardHistoryStore(null, root.FullName))
				Assert.True(initial.AddTextEntry("before", initial.CaptureGeneration));
			using (var store = new ClipboardHistoryStore(null, root.FullName) { WriteText = value => copied = value })
			{
				store.Load();
				Assert.Equal("before", Assert.Single(store.Entries).Text);
				int captured = store.CaptureGeneration;
				store.SetCaptureEnabled(false);
				Assert.False(store.AddTextEntry("late", captured));
				store.AddFilesEntry(["late.txt"], [], captured);
				Assert.True(store.TryCopyText("copied but private"));
				Assert.Equal("copied but private", copied);
				store.SetCaptureEnabled(true);
				Assert.False(store.AddTextEntry("stale", captured));
				store.AddFilesEntry(["stale.txt"], [], captured);
				string path = Path.Combine(root.FullName, "stale.png");
				File.WriteAllBytes(path, [1]);
				store.AddPictureEntry(new("stale", path, 1, 1), captured);
				Assert.False(File.Exists(path));
				Assert.Empty(store.Entries);
				Assert.Null(store.CurrentEntryKey);
			}
			using var reopened = new ClipboardHistoryStore(null, root.FullName);
			reopened.Load();
			Assert.Empty(reopened.Entries);
			Assert.True(reopened.AddTextEntry("new", reopened.CaptureGeneration));
			Assert.Equal("new", Assert.Single(reopened.Entries).Text);
		}
		finally { root.Delete(recursive: true); }
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, true)]
	[InlineData(true, false)]
	public async Task FileFeedbackFollowsActualWrite(bool exists, bool busy)
	{
		var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
		bool written = false;
		using var store = new ClipboardHistoryStore(action => queued.TrySetResult(action))
		{
			WriteFiles = _ =>
			{
				if (busy) throw new IOException("busy");
				written = true;
			}
		};
		store.SeedFiles(exists ? typeof(ClipboardHistoryStoreTests).Assembly.Location : Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
		bool? feedback = null;
		store.CopyEntry(0, ok => feedback = ok);
		var commit = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Null(feedback);
		Assert.Null(store.CurrentEntryKey);
		var original = AppLogger.Sink;
		try
		{
			AppLogger.Sink = _ => { };
			commit();
		}
		finally { AppLogger.Sink = original; }
		Assert.Equal(exists && !busy, written);
		Assert.Equal(written, feedback);
		Assert.Equal(written, store.CurrentEntryKey != null);
		Assert.Equal(exists, store.Entries.Count != 0);
	}

	[Fact]
	public async Task LateFileCheckCannotOverwriteNewerText()
	{
		var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
		var writes = new List<string>();
		using var store = new ClipboardHistoryStore(action => queued.TrySetResult(action))
		{
			WriteFiles = _ => writes.Add("files"), WriteText = writes.Add
		};
		store.SeedTexts("latest");
		store.SeedFiles(typeof(ClipboardHistoryStoreTests).Assembly.Location);
		store.CopyEntry(0, _ => Assert.Fail("Superseded request must not display feedback"));
		store.CopyEntry(1, ok => Assert.True(ok));
		(await queued.Task.WaitAsync(TimeSpan.FromSeconds(5)))();
		Assert.Equal(["latest"], writes);
		Assert.Equal("latest", store.CurrentEntryKey);
	}
}
