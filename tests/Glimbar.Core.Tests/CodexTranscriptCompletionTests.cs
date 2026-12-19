using System.Text;
using Glimbar.Core.Agents.Activity;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class CodexTranscriptCompletionTests : IDisposable
{
	private readonly string _directory = Path.Combine(Path.GetTempPath(), "glimbar-tests-" + Guid.NewGuid().ToString("N"));
	private readonly DateTimeOffset _activeSince = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

	public CodexTranscriptCompletionTests() => Directory.CreateDirectory(_directory);

	public void Dispose()
	{
		try
		{
			Directory.Delete(_directory, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	[Fact]
	public void AppendedTurnsAreEvaluatedIncrementally()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_started", _activeSince.AddSeconds(1)) + "\n");
		Assert.False(Check(reader, path));

		Append(path, Event("task_complete", _activeSince.AddSeconds(3)) + "\n");
		Assert.True(Check(reader, path));

		Append(path, Event("task_started", _activeSince.AddSeconds(4)) + "\n");
		Assert.False(Check(reader, path));

		Append(path, Event("task_complete", _activeSince.AddSeconds(-10)) + "\n");
		Assert.False(Check(reader, path));

		Append(path, Event("task_complete", _activeSince.AddSeconds(5)) + "\n");
		Assert.True(Check(reader, path));
		Assert.True(Check(reader, path), "an unchanged stamp reuses the cached evaluation");
	}

	[Fact]
	public void SplitLineIsEvaluatedOnlyWhenComplete()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_started", _activeSince) + "\n");
		Assert.False(Check(reader, path));

		string complete = Event("task_complete", _activeSince.AddSeconds(2));
		Append(path, complete[..(complete.Length / 2)]);
		Assert.False(Check(reader, path));

		Append(path, complete[(complete.Length / 2)..] + "\n");
		Assert.True(Check(reader, path));
	}

	[Fact]
	public void LastTurnEventDecidesAndNeedsATimestampInRange()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_complete", _activeSince.AddSeconds(1)) + "\n");
		Assert.True(Check(reader, path));

		Append(path, Event("task_started", _activeSince.AddSeconds(2)) + "\n");
		Assert.False(Check(reader, path));

		Append(path, "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}\n");
		Assert.False(Check(reader, path));

		// Clock tolerance keeps a completion just before the last signal valid.
		Append(path, Event("task_complete", _activeSince.AddSeconds(-1)) + "\r\n");
		Assert.True(Check(reader, path));

		Append(path, Event("turn_aborted", _activeSince.AddSeconds(-30)) + "\n");
		Assert.False(Check(reader, path));
	}

	[Fact]
	public void LongLineBeforeTheTailBoundaryStillFindsTheFollowingCompletion()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_started", _activeSince) + "\n");
		Assert.False(Check(reader, path));

		string huge = new('x', CodexTranscriptTailReader.MaxTailBytes + 4096);
		string complete = Event("task_complete", _activeSince.AddSeconds(1));
		Append(path, huge + "\n" + complete + "\n");
		Assert.True(Check(reader, path));
	}

	[Fact]
	public void EventThatFallsOutOfTheTailWindowIsNoLongerCounted()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_complete", _activeSince.AddSeconds(1)) + "\n");
		Assert.True(Check(reader, path));

		string filler = "{\"type\":\"response_item\",\"payload\":{\"text\":\"" + new string('a', 4096) + "\"}}\n";
		for (int index = 0; index < 80; index++)
		{
			Append(path, filler);
			Check(reader, path);
		}
		Assert.False(Check(reader, path));
	}

	[Fact]
	public void FirstLineTruncatedByTheTailWindowIsIgnored()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		string prefix = new string('p', 4096) + "\n";
		string complete = Event("task_complete", _activeSince.AddSeconds(1));
		int fillerLength = CodexTranscriptTailReader.MaxTailBytes - complete.Length - 1;
		File.WriteAllText(path, prefix + complete + "\n" + new string('y', fillerLength));
		Assert.False(Check(reader, path));

		// Moving the completion past the window boundary makes it visible.
		File.WriteAllText(path, prefix + "z\n" + complete + "\n" + new string('y', fillerLength - 2));
		Assert.True(Check(new CodexTranscriptTailReader(), path));
	}

	[Fact]
	public void TruncatedOrReplacedFileResetsTheIncrementalState()
	{
		string path = NewPath();
		CodexTranscriptTailReader reader = new();
		File.WriteAllText(path, Event("task_complete", _activeSince.AddSeconds(1)) + "\n");
		Assert.True(Check(reader, path));

		File.WriteAllText(path, Event("task_started", _activeSince.AddSeconds(2)) + "\n   ");
		File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
		Assert.False(Check(reader, path));

		File.WriteAllText(path, Event("task_complete", _activeSince.AddSeconds(3)) + "\n");
		File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));
		Assert.True(Check(reader, path));
	}

	[Fact]
	public void OneShotReaderAgreesWithIncrementalReader()
	{
		string path = NewPath();
		string complete = Event("task_complete", _activeSince.AddSeconds(1));
		File.WriteAllText(path, Event("task_started", _activeSince) + "\n" + complete[..20]);
		Assert.False(CodexTranscriptCompletion.HasFinishedTurn(path, _activeSince));
		Assert.False(Check(new CodexTranscriptTailReader(), path));

		File.WriteAllText(path, Event("task_started", _activeSince) + "\n" + complete + "\n");
		Assert.True(CodexTranscriptCompletion.HasFinishedTurn(path, _activeSince));
		Assert.True(Check(new CodexTranscriptTailReader(), path));

		File.WriteAllText(path, Event("task_started", _activeSince) + "\n" + complete + "\n" + Event("task_started", _activeSince.AddSeconds(2)) + "\n");
		Assert.False(CodexTranscriptCompletion.HasFinishedTurn(path, _activeSince));
		Assert.False(Check(new CodexTranscriptTailReader(), path));
	}

	private string NewPath() => Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".jsonl");

	private static void Append(string path, string text)
	{
		using FileStream stream = new(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
		byte[] bytes = Encoding.UTF8.GetBytes(text);
		stream.Write(bytes, 0, bytes.Length);
		stream.Flush();
	}

	private bool Check(CodexTranscriptTailReader reader, string path)
	{
		var file = new FileInfo(path);
		return reader.HasFinishedTurn(path, file.Length, file.LastWriteTimeUtc.Ticks, _activeSince);
	}

	private static string Event(string type, DateTimeOffset timestamp)
	{
		return $"{{\"timestamp\":\"{timestamp:O}\",\"type\":\"event_msg\",\"payload\":{{\"type\":\"{type}\"}}}}";
	}
}
