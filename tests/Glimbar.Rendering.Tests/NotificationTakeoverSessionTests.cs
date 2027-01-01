using System.IO;
using System.Text.Json;
using Glimbar.Platform.Windows;
using Xunit;

namespace Glimbar.Tests;

public sealed class NotificationTakeoverSessionTests : IDisposable
{
	private const string Unrestricted = "Microsoft.QuietHoursProfile.Unrestricted";
	private const string Priority = "Microsoft.QuietHoursProfile.PriorityOnly";
	private const string Alarms = "Microsoft.QuietHoursProfile.AlarmsOnly";
	private readonly string _directory = Path.Combine(Path.GetTempPath(), $"Glimbar.Takeover-{Guid.NewGuid():N}");
	private string JournalPath => Path.Combine(_directory, "session.json");
	private string? _profile = Unrestricted;
	private readonly List<string> _writes = [];
	private int _reads;

	private string? Read() { _reads++; return _profile; }
	private bool Set(string profile) { _writes.Add(profile); _profile = profile; return true; }
	private NotificationTakeoverSession Create() => new(Read, Set, Priority, JournalPath);

	[Fact]
	public void ConstructionIsInertAndJournalIsDurableBeforeApplying()
	{
		using var session = new NotificationTakeoverSession(Read, profile =>
		{
			using var journal = JsonDocument.Parse(File.ReadAllText(JournalPath));
			Assert.Equal(Unrestricted, journal.RootElement.GetProperty("OriginalProfile").GetString());
			Assert.Equal(Priority, journal.RootElement.GetProperty("TargetProfile").GetString());
			return Set(profile);
		}, Priority, JournalPath);
		Assert.Equal(0, _reads);
		Assert.False(Directory.Exists(_directory));
		session.Update(true, 0);
		Assert.True(session.IsApplied);
		Assert.Equal(Priority, _profile);
		Assert.False(File.Exists(JournalPath + ".tmp"));
		for (int i = 1; i < 50; i++)
			session.Update(true, i / 10d);
		Assert.Equal(1, _reads);
		Assert.Equal([Priority], _writes);
		session.Update(true, 5);
		Assert.Equal(2, _reads);
	}

	[Fact]
	public void ClosingAndRepeatedDisposeRestoreOnlyOnce()
	{
		var session = Create();
		session.Update(true, 0);
		session.Update(false, 0.1);
		Assert.False(session.IsApplied);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
		session.Dispose();
		session.Dispose();
		session.Update(true, 10);
		Assert.Equal([Priority, Unrestricted], _writes);
	}

	[Fact]
	public void DisposeWithoutAnOffUpdateRestoresTheOriginalProfile()
	{
		_profile = Alarms;
		var session = Create();
		session.Update(true, 0);
		session.Dispose();
		Assert.False(session.IsApplied);
		Assert.Equal(Alarms, _profile);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void ForcedExitIsRecoveredOnTheNextStartupEvenWhenTakeoverIsDisabled()
	{
		// No Dispose: simulate a process killed after changing the profile.
		Create().Update(true, 0);
		using var restarted = Create();
		restarted.Update(false, 0);
		Assert.False(restarted.IsApplied);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
		using var anotherStartup = Create();
		anotherStartup.Update(false, 0);
		Assert.Equal([Priority, Unrestricted], _writes);
	}

	[Fact]
	public void RecoveryUsesTheJournalTargetRatherThanTheNewTarget()
	{
		Create().Update(true, 0);
		using var restarted = new NotificationTakeoverSession(Read, Set, Alarms, JournalPath);
		restarted.Update(false, 0);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
	}

	[Theory]
	[InlineData(false, Alarms)]
	[InlineData(true, Alarms)]
	[InlineData(true, Unrestricted)]
	public void ManualChangeAfterACrashIsNeverOverwritten(bool wanted, string manualProfile)
	{
		Create().Update(true, 0);
		_profile = manualProfile;
		using var restarted = Create();
		restarted.Update(wanted, 0);
		restarted.Update(wanted, 5);
		Assert.False(restarted.IsApplied);
		Assert.Equal(manualProfile, _profile);
		Assert.Equal([Priority], _writes);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void LiveManualChangeYieldsUntilExplicitlyDisabledAndEnabledAgain()
	{
		using var session = Create();
		session.Update(true, 0);
		_profile = Alarms;
		session.Update(true, 5);
		Assert.False(session.IsApplied);
		Assert.False(File.Exists(JournalPath));
		session.Update(true, 10);
		session.Update(true, 20);
		Assert.Equal(Alarms, _profile);
		Assert.Equal([Priority], _writes);
		session.Update(false, 21);
		session.Update(true, 22);
		Assert.True(session.IsApplied);
		session.Dispose();
		Assert.Equal(Alarms, _profile);
	}

	[Fact]
	public void ManualChangeImmediatelyBeforeDisposeIsPreserved()
	{
		var session = Create();
		session.Update(true, 0);
		_profile = Alarms;
		session.Dispose();
		Assert.Equal(Alarms, _profile);
		Assert.Equal([Priority], _writes);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void PersistenceFailureNeverChangesFocusAssistAndRetriesAreThrottled()
	{
		Directory.CreateDirectory(_directory);
		string blocker = Path.Combine(_directory, "not-a-directory");
		File.WriteAllText(blocker, "blocked");
		using var session = new NotificationTakeoverSession(Read, Set, Priority, Path.Combine(blocker, "session.json"));
		session.Update(true, 0);
		Assert.False(session.IsApplied);
		Assert.Equal(Unrestricted, _profile);
		Assert.Empty(_writes);
		int reads = _reads;
		for (int i = 1; i < 50; i++)
			session.Update(true, i / 10d);
		Assert.Equal(reads, _reads);
		File.Delete(blocker);
		session.Update(true, 5);
		Assert.True(session.IsApplied);
		Assert.Equal([Priority], _writes);
	}

	[Fact]
	public void FailedStartupRecoveryKeepsTheOldJournalAndBlocksNewTakeoverUntilRetry()
	{
		Create().Update(true, 0);
		string journal = File.ReadAllText(JournalPath);
		bool allowRestore = false;
		using var restarted = new NotificationTakeoverSession(Read, profile =>
		{
			if (!allowRestore)
			{
				_writes.Add(profile);
				return false;
			}
			return Set(profile);
		}, Alarms, JournalPath);
		restarted.Update(true, 0);
		Assert.False(restarted.IsApplied);
		Assert.Equal(journal, File.ReadAllText(JournalPath));
		Assert.Equal(Priority, _profile);
		restarted.Update(true, 1);
		Assert.Equal([Priority, Unrestricted], _writes);
		allowRestore = true;
		restarted.Update(true, 5);
		Assert.True(restarted.IsApplied);
		Assert.Equal([Priority, Unrestricted, Unrestricted, Alarms], _writes);
		restarted.Dispose();
		Assert.Equal(Unrestricted, _profile);
	}

	[Fact]
	public void FailedEnableCanRetryWithoutPerFrameIo()
	{
		bool allowSet = false;
		using var session = new NotificationTakeoverSession(Read, profile =>
		{
			_writes.Add(profile);
			if (!allowSet)
				return false;
			_profile = profile;
			return true;
		}, Priority, JournalPath);
		session.Update(true, 0);
		Assert.False(session.IsApplied);
		Assert.True(File.Exists(JournalPath));
		for (int i = 1; i < 50; i++)
			session.Update(true, i / 10d);
		Assert.Equal(1, _reads);
		Assert.Equal([Priority], _writes);
		allowSet = true;
		session.Update(true, 5);
		Assert.True(session.IsApplied);
		Assert.Equal([Priority, Priority], _writes);
	}

	[Fact]
	public void PartialEnableFailureCanStillBeRestored()
	{
		using var session = new NotificationTakeoverSession(Read, profile =>
		{
			Set(profile);
			return profile != Priority;
		}, Priority, JournalPath);
		session.Update(true, 0);
		Assert.False(session.IsApplied);
		Assert.Equal(Priority, _profile);
		session.Update(false, 1);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void LockedJournalIsNotReplacedAndRecoveryRetriesAfterUnlock()
	{
		Create().Update(true, 0);
		using var restarted = Create();
		using (File.Open(JournalPath, FileMode.Open, FileAccess.Read, FileShare.None))
		{
			restarted.Update(true, 0);
			Assert.False(restarted.IsApplied);
			Assert.Equal([Priority], _writes);
		}
		restarted.Update(false, 5);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void FailedJournalDeletionRetriesCleanupWithoutRestoringTwice()
	{
		using var session = Create();
		session.Update(true, 0);
		using (File.Open(JournalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			session.Update(false, 1);
			Assert.False(session.IsApplied);
			Assert.Equal(Unrestricted, _profile);
			Assert.True(File.Exists(JournalPath));
		}
		session.Update(false, 6);
		Assert.False(File.Exists(JournalPath));
		Assert.Equal([Priority, Unrestricted], _writes);
	}

	[Fact]
	public void ManualYieldWithFailedCleanupDoesNotRestoreEvenIfTheUserLaterSelectsTheTarget()
	{
		using var session = Create();
		session.Update(true, 0);
		using (File.Open(JournalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			_profile = Alarms;
			session.Update(true, 5);
			Assert.False(session.IsApplied);
			Assert.True(File.Exists(JournalPath));
		}
		_profile = Priority;
		session.Update(true, 10);
		Assert.False(File.Exists(JournalPath));
		Assert.Equal([Priority], _writes);
		Assert.Equal(Priority, _profile);
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	[InlineData("{}")]
	[InlineData("{\"OriginalProfile\":\"\",\"TargetProfile\":\"priority\"}")]
	public void InvalidJournalIsPreservedAndBlocksNewTakeover(string contents)
	{
		Directory.CreateDirectory(_directory);
		File.WriteAllText(JournalPath, contents);
		using var session = Create();
		session.Update(true, 0);
		session.Update(true, 5);
		session.Dispose();
		Assert.False(session.IsApplied);
		Assert.Empty(_writes);
		Assert.Equal(contents, File.ReadAllText(JournalPath));
	}

	[Fact]
	public void UnavailableProfileNeverGuessesAnOriginalAndRecoveryKeepsItsJournal()
	{
		_profile = null;
		using (var unavailable = Create())
		{
			unavailable.Update(true, 0);
			Assert.False(unavailable.IsApplied);
			Assert.False(File.Exists(JournalPath));
		}
		_profile = Unrestricted;
		Create().Update(true, 0);
		string journal = File.ReadAllText(JournalPath);
		_profile = null;
		using var restarted = Create();
		restarted.Update(true, 0);
		Assert.False(restarted.IsApplied);
		Assert.Equal(journal, File.ReadAllText(JournalPath));
		_profile = Priority;
		restarted.Update(false, 5);
		Assert.Equal(Unrestricted, _profile);
	}

	[Fact]
	public void FailedRestoreAtExitRetainsJournalForTheNextProcess()
	{
		var session = new NotificationTakeoverSession(Read, profile => profile == Priority && Set(profile), Priority, JournalPath);
		session.Update(true, 0);
		session.Dispose();
		Assert.False(session.IsApplied);
		Assert.True(File.Exists(JournalPath));
		Assert.Equal(Priority, _profile);
		using var restarted = Create();
		restarted.Update(false, 0);
		Assert.Equal(Unrestricted, _profile);
		Assert.False(File.Exists(JournalPath));
	}

	[Fact]
	public void AlreadySelectedTargetDoesNotNeedASetterAndIsNotTurnedOffOnExit()
	{
		_profile = Priority;
		var session = Create();
		session.Update(true, 0);
		Assert.True(session.IsApplied);
		session.Dispose();
		Assert.Equal(Priority, _profile);
		Assert.Empty(_writes);
		Assert.False(File.Exists(JournalPath));
	}

	public void Dispose()
	{
		if (Directory.Exists(_directory))
			Directory.Delete(_directory, recursive: true);
	}
}
