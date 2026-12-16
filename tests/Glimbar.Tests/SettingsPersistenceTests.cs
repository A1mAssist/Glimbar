#nullable enable

using System.IO;
using System.Text;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class SettingsPersistenceTests : IDisposable
{
	private const string Original = """{"NoteText":"original","UnknownField":42}""";
	private const string Pending = """{"NoteText":"pending","UnknownField":99}""";
	private const string Previous = """{"NoteText":"previous"}""";
	private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("Glimbar-Settings-");
	private string MainFile => Path.Combine(_directory.FullName, "settings.json");
	private string TemporaryFile => MainFile + ".tmp";
	private string BackupFile => MainFile + ".bak";

	public void Dispose() => _directory.Delete(recursive: true);

	[Fact]
	public void FirstLaunch_UsesIndependentRoamingSettingsAndMutex()
	{
		Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Glimbar", "settings.json"), GlimbarAppDataPaths.SettingsFile);
		Assert.Equal(@"Local\Glimbar.SingleInstance", Glimbar.App.Program.SingleInstanceMutexName);
		File.WriteAllText(MainFile, Original);
		string target = Path.Combine(_directory.FullName, "Glimbar", "settings.json");
		Assert.Equal(new AppSettings().NoteText, new SettingsStore(target).Load().NoteText);
		Assert.False(File.Exists(target));
	}

	[Fact]
	public void TaskbarMediaAndSecondsPersistIndependentlyAcrossRestarts()
	{
		File.WriteAllText(MainFile, Original);
		var store = new SettingsStore(MainFile);
		var legacy = store.Load();
		Assert.True(legacy.TaskbarMediaControls);
		Assert.False(legacy.TaskbarClockSeconds);
		store.Save(legacy with { TaskbarClockSeconds = true });
		var seconds = new SettingsStore(MainFile).Load();
		Assert.True(seconds.TaskbarClockSeconds);
		Assert.True(seconds.TaskbarMediaControls);
		store.Save(seconds with { TaskbarMediaControls = false });
		var restored = new SettingsStore(MainFile).Load();
		Assert.True(restored.TaskbarClockSeconds);
		Assert.False(restored.TaskbarMediaControls);
	}

	[Fact]
	public void ShowMediaWhenHiddenDefaultsOffAndPersistsIndependently()
	{
		File.WriteAllText(MainFile, "{\"NoteText\":\"older\"}");
		var store = new SettingsStore(MainFile);
		Assert.False(store.Load().ShowMediaWhenHidden);
		store.Save(store.Load() with { HiddenUntilHover = true, ShowMediaWhenHidden = true });
		var restored = new SettingsStore(MainFile).Load();
		Assert.True(restored.HiddenUntilHover);
		Assert.True(restored.ShowMediaWhenHidden);
		store.Save(restored with { ShowMediaWhenHidden = false });
		Assert.False(new SettingsStore(MainFile).Load().ShowMediaWhenHidden);
	}

	[Fact]
	public void EverythingSearchPersistsExplicitOffAndDefaultsOnForOlderFiles()
	{
		File.WriteAllText(MainFile, """{"NoteText":"older"}""");
		var store = new SettingsStore(MainFile);
		Assert.True(store.Load().EverythingSearch);
		store.Save(store.Load() with { EverythingSearch = false });
		Assert.False(new SettingsStore(MainFile).Load().EverythingSearch);
	}

	[Fact]
	public void SavedProgressBarMigratesToPlainLineOnceAndLaterChoicesPersist()
	{
		File.WriteAllText(MainFile, """{"ProgressBar":"shape"}""");
		var store = new SettingsStore(MainFile);
		var migrated = store.Load();
		Assert.Equal("simple", migrated.ProgressBar);
		Assert.Equal(AppSettings.CurrentSettingsSchema, migrated.SettingsSchema);

		store.Save(migrated with { ProgressBar = "hearts" });
		Assert.Equal("hearts", new SettingsStore(MainFile).Load().ProgressBar);

		// A fresh in-memory choice is tagged current when saved, so it is not treated as legacy.
		store.Save(new AppSettings { ProgressBar = "comet" });
		Assert.Equal("comet", new SettingsStore(MainFile).Load().ProgressBar);
	}

	[Fact]
	public void Save_CreatesDirectoryAndRotatesTheExactPreviousFile()
	{
		string file = Path.Combine(_directory.FullName, "nested", "settings.json");
		var store = new SettingsStore(file);
		Assert.Equal(new AppSettings().NoteText, store.Load().NoteText);
		Assert.False(Directory.Exists(Path.GetDirectoryName(file)));

		store.Save(new AppSettings { NoteText = "café 月", SlimWhenCovered = false });
		byte[] first = File.ReadAllBytes(file);
		Assert.False(first.AsSpan().StartsWith(Encoding.UTF8.Preamble));
		Assert.False(File.Exists(file + ".bak"));
		var loaded = store.Load();
		Assert.Equal("café 月", loaded.NoteText);
		Assert.False(loaded.SlimWhenCovered);

		store.Save(() => loaded with { NoteText = "second" });
		Assert.Equal(first, File.ReadAllBytes(file + ".bak"));
		Assert.Equal("second", store.Load().NoteText);
		Assert.False(File.Exists(file + ".tmp"));
	}

	[Fact]
	public void Save_PersistsOnlyTheProtectedObsPasswordAndCanReloadIt()
	{
		const string secret = "synthetic-settings-test-secret";
		var settings = new AppSettings { ObsPassword = secret };
		var store = new SettingsStore(MainFile);

		store.Save(settings);

		string json = File.ReadAllText(MainFile);
		using var document = JsonDocument.Parse(json);
		string protectedValue = document.RootElement.GetProperty("ObsPasswordProtected").GetString()!;
		Assert.StartsWith("dpapi:", protectedValue, StringComparison.Ordinal);
		Assert.Equal(settings.ObsPasswordProtected, protectedValue);
		Assert.DoesNotContain(secret, json);
		Assert.False(document.RootElement.TryGetProperty("ObsPassword", out _));
		Assert.Equal(secret, store.Load().ObsPassword);
	}

	[Fact]
	public void Load_NormalizesOnlyInMemory()
	{
		const string json = """
            {
              "ObsPort": 0, "NotifyPort": 80,
              "CustomAgents": [null, " Alice ", "alice", "!", "Bob"],
              "Hotkeys": [null, {"Action":"TOGGLE-CARD","Gesture":null}]
            }
            """;
		File.WriteAllText(MainFile, json);
		var store = new SettingsStore(MainFile);

		AppSettings loaded = store.Load();

		var defaults = new AppSettings();
		Assert.Equal(defaults.ObsPort, loaded.ObsPort);
		Assert.Equal(defaults.NotifyPort, loaded.NotifyPort);
		Assert.Equal(new[] { "Alice", "Bob" }, loaded.CustomAgents);
		var toggle = Assert.Single(loaded.Hotkeys, key => key.Action.Equals("toggle-card", StringComparison.OrdinalIgnoreCase));
		Assert.Equal(string.Empty, toggle.Gesture);
		Assert.Contains(loaded.Hotkeys, key => key.Action == "play-pause");
		Assert.Equal(json, File.ReadAllText(MainFile));
	}

	[Fact]
	public void Load_LogsAddedDefaultHotkeysInOrder()
	{
		File.WriteAllText(MainFile, """{"Hotkeys":[{"Action":"toggle-card","Gesture":"Ctrl+X"}]}""");
		var messages = new List<string>();
		var store = new SettingsStore(MainFile) { Log = messages.Add };

		AppSettings settings = store.Load();

		string[] addedActions =
		[
			"play-pause", "timer", "hide", "mic-mute", "obs-record", "output", "color-pick",
			"screenshot", "screen-record", "chat-drawer"
		];
		Assert.Equal(11, settings.Hotkeys.Count);
		Assert.Equal(new[] { "Settings: default hotkey added for " + string.Join(", ", addedActions) }, messages);
	}

	[Fact]
	public void MissingMain_LeavesALoneBackupUntouched()
	{
		File.WriteAllText(BackupFile, Previous);
		Assert.Equal(new AppSettings().NoteText, new SettingsStore(MainFile).Load().NoteText);
		Assert.False(File.Exists(MainFile));
		Assert.Equal(Previous, File.ReadAllText(BackupFile));
	}

	[Theory]
	[InlineData(Pending, "pending", Pending)]
	[InlineData("{", "previous", Previous)]
	public void MissingMain_UsesPendingThenBackupAndCopiesTheSourceVerbatim(string temporary, string note, string expected)
	{
		File.WriteAllText(TemporaryFile, temporary);
		File.WriteAllText(BackupFile, Previous);

		Assert.Equal(note, new SettingsStore(MainFile).Load().NoteText);
		Assert.Equal(expected, File.ReadAllText(MainFile));
		Assert.Equal(temporary, File.ReadAllText(TemporaryFile));
		Assert.Equal(Previous, File.ReadAllText(BackupFile));
	}

	[Theory]
	[InlineData(-1, Pending)]
	[InlineData(0, Pending)]
	[InlineData(1, "{")]
	public void Load_IgnoresOlderEqualOrInvalidTemporaryFiles(int timeOffset, string temporary)
	{
		SeedPendingFile(temporary, timeOffset);
		Assert.Equal("original", new SettingsStore(MainFile).Load().NoteText);
		Assert.Equal(Original, File.ReadAllText(MainFile));
		Assert.Equal(temporary, File.ReadAllText(TemporaryFile));
		Assert.False(File.Exists(BackupFile));
	}

	[Fact]
	public void Load_PromotesNewerTemporaryFileWithoutDiscardingUnknownProperties()
	{
		SeedPendingFile(Pending, 1);
		File.WriteAllText(BackupFile, Previous);
		Assert.Equal("pending", new SettingsStore(MainFile).Load().NoteText);
		Assert.Equal(Pending, File.ReadAllText(MainFile));
		Assert.Equal(Original, File.ReadAllText(BackupFile));
		Assert.False(File.Exists(TemporaryFile));
	}

	[Fact]
	public void Load_UsesPendingSettingsEvenWhenPromotionIsBlocked()
	{
		SeedPendingFile(Pending, 1);
		using (File.Open(MainFile, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			Assert.Equal("pending", new SettingsStore(MainFile).Load().NoteText);
		}
		Assert.Equal(Original, File.ReadAllText(MainFile));
		Assert.Equal(Pending, File.ReadAllText(TemporaryFile));
	}

	[Theory]
	[InlineData("{", Previous, "previous")]
	[InlineData("null", "not JSON", "")]
	[InlineData("{\"ObsPort\":\"private-value\"}", null, "")]
	public void InvalidMain_ArchivesOriginalBeforeFallingBack(string invalid, string? backup, string expected)
	{
		File.WriteAllText(MainFile, invalid);
		if (backup is not null)
			File.WriteAllText(BackupFile, backup);
		var messages = new List<string>();
		var store = new SettingsStore(MainFile) { Log = messages.Add };

		Assert.Equal(expected, store.Load().NoteText);
		Assert.False(File.Exists(MainFile));
		Assert.Equal(invalid, ReadPreservedOriginal());
		Assert.DoesNotContain(messages, message => message.Contains("private-value", StringComparison.Ordinal));
		store.Save(new AppSettings { NoteText = "replacement" });
		Assert.Equal("replacement", store.Load().NoteText);
		Assert.Equal(invalid, ReadPreservedOriginal());
		if (backup is not null)
			Assert.Equal(backup, File.ReadAllText(BackupFile));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void BlockedReadOrQuarantine_RequiresACopyBeforeAnyOverwrite(bool blockRead)
	{
		string original = blockRead ? Original : "{broken";
		File.WriteAllText(MainFile, original);
		File.WriteAllText(BackupFile, Previous);
		var store = new SettingsStore(MainFile);
		using (File.Open(MainFile, FileMode.Open, FileAccess.Read, blockRead ? FileShare.None : FileShare.Read))
		{
			Assert.Equal("previous", store.Load().NoteText);
		}
		using (File.Open(MainFile, FileMode.Open, FileAccess.Read, FileShare.None))
		{
			store.Save(new AppSettings { NoteText = "blocked" });
			Assert.False(File.Exists(TemporaryFile));
		}
		Assert.Equal(original, File.ReadAllText(MainFile));
		Assert.Equal(Previous, File.ReadAllText(BackupFile));

		store.Save(new AppSettings { NoteText = "saved" });
		Assert.Equal(original, ReadPreservedOriginal());
		Assert.Equal(original, File.ReadAllText(BackupFile));
		Assert.Equal("saved", store.Load().NoteText);
	}

	[Fact]
	public void FailedReplacement_RetriesSixTimesWithoutResamplingAndLeavesARecoverableFile()
	{
		File.WriteAllText(MainFile, Original);
		File.WriteAllText(BackupFile, Previous);
		int calls = 0, attempts = 0;
		var messages = new List<string>();
		var store = new SettingsStore(MainFile)
		{
			Log = messages.Add,
			ReplaceFile = (_, _, _) =>
			{
				attempts++;
				throw new IOException("private-value");
			}
		};
		store.Save(() => new AppSettings { NoteText = $"snapshot-{++calls}" });

		Assert.Equal(1, calls);
		Assert.Equal(6, attempts);
		Assert.Equal(Original, File.ReadAllText(MainFile));
		Assert.Equal(Previous, File.ReadAllText(BackupFile));
		Assert.DoesNotContain(messages, message => message.Contains("private-value", StringComparison.Ordinal));
		File.SetLastWriteTimeUtc(MainFile, DateTime.UtcNow.AddMinutes(-5));
		Assert.Equal("snapshot-1", new SettingsStore(MainFile).Load().NoteText);
		Assert.Equal(Original, File.ReadAllText(BackupFile));
		Assert.False(File.Exists(TemporaryFile));
	}

	[Theory]
	[InlineData(1175)]
	[InlineData(1176)]
	[InlineData(1177)]
	public void WindowsReplaceFailure_SwitchesOnlyThisStoreToInPlaceWrites(int code)
	{
		File.WriteAllText(MainFile, Original);
		int attempts = 0;
		var store = new SettingsStore(MainFile)
		{
			ReplaceFile = (_, _, _) =>
			{
				attempts++;
				throw new IOException("replace failed", unchecked((int)0x80070000) | code);
			}
		};
		store.Save(new AppSettings { NoteText = "first" });
		Assert.Equal(Original, File.ReadAllText(BackupFile));
		string first = File.ReadAllText(MainFile);
		store.Save(new AppSettings { NoteText = "second" });
		Assert.Equal(1, attempts);
		Assert.Equal(first, File.ReadAllText(BackupFile));
		Assert.Equal("second", store.Load().NoteText);
		Assert.False(File.Exists(TemporaryFile));

		string other = Path.Combine(_directory.FullName, "other.json");
		File.WriteAllText(other, Original);
		var independent = new SettingsStore(other)
		{
			ReplaceFile = (_, _, _) => throw new UnauthorizedAccessException()
		};
		independent.Save(new AppSettings { NoteText = "denied" });
		Assert.Equal(Original, File.ReadAllText(other));
		Assert.True(File.Exists(other + ".tmp"));
	}

	[Fact]
	public void UnsupportedReplace_CopiesBackupBeforeMovingTheNewFile()
	{
		File.WriteAllText(MainFile, Original);
		var store = new SettingsStore(MainFile)
		{
			ReplaceFile = (_, _, _) => throw new PlatformNotSupportedException()
		};
		store.Save(new AppSettings { NoteText = "moved" });
		Assert.Equal("moved", store.Load().NoteText);
		Assert.Equal(Original, File.ReadAllText(BackupFile));
		Assert.False(File.Exists(TemporaryFile));
	}

	[Fact]
	public void InPlaceSave_ReportsBlockedBackupOnceAndTriesItOnLaterSaves()
	{
		File.WriteAllText(MainFile, Original);
		Directory.CreateDirectory(BackupFile);
		var messages = new List<string>();
		var store = new SettingsStore(MainFile)
		{
			Log = messages.Add,
			ReplaceFile = (_, _, _) => throw new IOException("replace failed", 1175)
		};
		store.Save(new AppSettings { NoteText = "first" });
		store.Save(new AppSettings { NoteText = "second" });
		Assert.Equal("second", store.Load().NoteText);
		Assert.Single(messages, message => message.Contains("backup", StringComparison.OrdinalIgnoreCase));

		Directory.Delete(BackupFile);
		string second = File.ReadAllText(MainFile);
		store.Save(new AppSettings { NoteText = "third" });
		Assert.Equal(second, File.ReadAllText(BackupFile));
	}

	[Fact]
	public async Task ConcurrentSnapshots_SeeThePrecedingCommit()
	{
		var store = new SettingsStore(MainFile);
		store.Save(new AppSettings { NoteText = "" });
		await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => store.Save(() =>
		{
			var current = store.Load();
			return current with { NoteText = current.NoteText + "x" };
		}))));

		Assert.Equal("xxxxxxxx", store.Load().NoteText);
		using var backup = JsonDocument.Parse(File.ReadAllBytes(BackupFile));
		Assert.Equal("xxxxxxx", backup.RootElement.GetProperty("NoteText").GetString());
		Assert.False(File.Exists(TemporaryFile));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SaveQueue_PreservesLastEditAcrossFileContentionAndExit(bool lockMain)
	{
		var store = new SettingsStore(MainFile);
		store.Save(new AppSettings { NoteText = "previous" });
		var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using var queue = new SettingsSaveQueue(store.TrySave, () => failed.TrySetResult());
		using (File.Open(lockMain ? MainFile : TemporaryFile, FileMode.OpenOrCreate, FileAccess.ReadWrite,
			lockMain ? FileShare.Read : FileShare.None))
		{
			queue.Enqueue(new AppSettings { NoteText = "changed" });
			if (lockMain)
				await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
			else
				queue.Dispose();
		}
		queue.Dispose();
		Assert.Equal("changed", new SettingsStore(MainFile).Load().NoteText);
		Assert.Equal("previous", AppSettings.ParseStoredJson(File.ReadAllText(BackupFile))!.NoteText);
	}

	[Fact]
	public async Task SaveQueue_DrainsInFlightWriteAndCoalescesLaterEdits()
	{
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using var resume = new ManualResetEventSlim();
		var writes = new List<string>();
		using var queue = new SettingsSaveQueue(snapshot =>
		{
			writes.Add(snapshot.NoteText);
			started.TrySetResult();
			return resume.Wait(TimeSpan.FromSeconds(5));
		}, () => { });
		queue.Enqueue(new AppSettings { NoteText = "first" });
		await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		queue.Enqueue(new AppSettings { NoteText = "middle" });
		queue.Enqueue(new AppSettings { NoteText = "last" });
		var closing = Task.Run(queue.Dispose);
		resume.Set();
		await closing.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(new[] { "first", "last" }, writes);
	}

	[Fact]
	public async Task SaveQueue_ManualRetryKeepsFailedSnapshotUntilSuccess()
	{
		int attempts = 0;
		var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var queue = new SettingsSaveQueue(snapshot => ++attempts > 1 && saved.TrySetResult(snapshot.NoteText),
			() => failed.TrySetResult());
		queue.Enqueue(new AppSettings { NoteText = "retained" });
		await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
		queue.Retry();
		Assert.Equal("retained", await saved.Task.WaitAsync(TimeSpan.FromSeconds(5)));
		queue.Dispose();
		Assert.Equal(2, attempts);
	}

	private void SeedPendingFile(string temporary, int offsetMinutes)
	{
		File.WriteAllText(MainFile, Original);
		File.WriteAllText(TemporaryFile, temporary);
		DateTime baseline = DateTime.UtcNow.AddMinutes(-5);
		File.SetLastWriteTimeUtc(MainFile, baseline);
		File.SetLastWriteTimeUtc(TemporaryFile, baseline.AddMinutes(offsetMinutes));
	}

	private string ReadPreservedOriginal() =>
		File.ReadAllText(Assert.Single(Directory.EnumerateFiles(_directory.FullName, "settings.json.bad-*")));
}
