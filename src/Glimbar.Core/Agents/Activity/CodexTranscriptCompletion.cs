using System;
using System.IO;

namespace Glimbar.Core.Agents.Activity;

public static class CodexTranscriptCompletion
{
	// Codex appends a task_complete event when a turn ends. Reading the tail
	// recovers that end state when the Stop hook is missed or delayed.
	public static bool HasFinishedTurn(string path, DateTimeOffset activeSince)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		try
		{
			var file = new FileInfo(path);
			if (!file.Exists)
			{
				return false;
			}
			long length = file.Length;
			if (length <= 0)
			{
				return false;
			}
			return new CodexTranscriptTailReader().HasFinishedTurn(path, length, file.LastWriteTimeUtc.Ticks, activeSince);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return false;
		}
	}
}
