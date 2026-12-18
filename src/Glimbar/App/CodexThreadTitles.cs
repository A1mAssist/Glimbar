using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

// Codex keeps thread titles in its home index, not in rollout transcripts.
internal static class CodexThreadTitles
{
	private static readonly object Sync = new();
	private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
	private static string s_IndexPath = "";
	private static long s_Length = -1;
	private static long s_WriteTicks;

	public static string Find(string sessionId)
	{
		if (sessionId.Length == 0)
			return "";
		string indexPath = Path.Combine(AgentHookConfigurator.GetCodexHomeDirectory(), "session_index.jsonl");
		try
		{
			var file = new FileInfo(indexPath);
			if (!file.Exists)
				return "";
			long length = file.Length;
			long writeTicks = file.LastWriteTimeUtc.Ticks;
			lock (Sync)
			{
				if (indexPath != s_IndexPath || length != s_Length || writeTicks != s_WriteTicks)
				{
					Names.Clear();
					using var stream = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
					using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
					while (reader.ReadLine() is { } line)
					{
						if (line.Length == 0)
							continue;
						try
						{
							using JsonDocument document = JsonDocument.Parse(line);
							JsonElement root = document.RootElement;
							if (root.ValueKind != JsonValueKind.Object
								|| !root.TryGetProperty("id", out JsonElement idElement) || idElement.ValueKind != JsonValueKind.String
								|| !root.TryGetProperty("thread_name", out JsonElement nameElement) || nameElement.ValueKind != JsonValueKind.String)
								continue;
							string? id = idElement.GetString();
							string? name = nameElement.GetString()?.Trim();
							if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
								Names[id] = name;
						}
						catch (JsonException)
						{
							// Codex may be midway through appending a line; the next append makes it whole.
						}
					}
					s_IndexPath = indexPath;
					s_Length = length;
					s_WriteTicks = writeTicks;
				}
				return Names.TryGetValue(sessionId, out string? title) ? title : "";
			}
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return "";
		}
	}
}
