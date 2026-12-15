using System.IO;
using Glimbar.App;

namespace Glimbar.Tests;

public sealed class LogFileBufferTests : IDisposable
{
	private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("glimbar-log-");
	private string LogPath => Path.Combine(_directory.FullName, "glimbar.log");

	private string[] ReadActiveLog()
	{
		using var file = File.Open(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		using var reader = new StreamReader(file);
		return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
	}

	[Fact]
	public void OverflowReportsDiscardedMessagesAndKeepsFatalLineLast()
	{
		using var log = new LogFileBuffer(LogPath, capacity: 2);
		log.Enqueue("first");
		log.Enqueue("second");
		log.Enqueue("overflow");
		Assert.True(log.Drain(flushToDisk: true, finalLine: "Fatal failure"));
		Assert.False(log.HasPendingLines);
		Assert.Equal(["(1 log lines dropped: too many at once)", "first", "second", "Fatal failure"], ReadActiveLog());
	}

	[Fact]
	public void FailedOpenRetainsQueueUntilDirectoryIsWritable()
	{
		Directory.CreateDirectory(LogPath);
		using var log = new LogFileBuffer(LogPath);
		log.Enqueue("recover");
		Assert.False(log.Drain());
		Assert.True(log.HasPendingLines);
		Directory.Delete(LogPath);
		Assert.True(log.Drain());
		Assert.Equal(["recover"], ReadActiveLog());
	}

	[Fact]
	public void RotationArchivesCurrentFileAndReopensForRemainingLines()
	{
		File.WriteAllText(LogPath, new string('x', 2 * 1024 * 1024));
		using var log = new LogFileBuffer(LogPath);
		log.Enqueue("last in archive");
		log.Enqueue("first in current");
		Assert.True(log.Drain());
		Assert.EndsWith("last in archive" + Environment.NewLine, File.ReadAllText(LogPath + ".old"));
		Assert.Equal(["first in current"], ReadActiveLog());
	}

	[Fact]
	public void ConcurrentWritersDoNotLoseLinesWhenDrainedDuringProduction()
	{
		using var log = new LogFileBuffer(LogPath);
		Parallel.For(0, 500, i =>
		{
			log.Enqueue($"line {i}");
			if (i % 100 == 0) Assert.True(log.Drain());
		});
		Assert.True(log.Drain());
		var lines = ReadActiveLog();
		Assert.Equal(500, lines.Length);
		Assert.True(lines.ToHashSet().SetEquals(Enumerable.Range(0, 500).Select(i => $"line {i}")));
	}

	public void Dispose() => _directory.Delete(recursive: true);
}
