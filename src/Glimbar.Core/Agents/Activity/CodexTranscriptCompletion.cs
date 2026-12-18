using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Glimbar.Core.Agents.Activity;

public static class CodexTranscriptCompletion
{
	private const int TailBytes = 256 * 1024;
	private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);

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
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long length = stream.Length;
			if (length <= 0)
			{
				return false;
			}
			int readLength = (int)Math.Min(length, TailBytes);
			long start = length - readLength;
			stream.Seek(start, SeekOrigin.Begin);
			byte[] buffer = new byte[readLength];
			int read = 0;
			while (read < readLength)
			{
				int count = stream.Read(buffer, read, readLength - read);
				if (count <= 0)
				{
					break;
				}
				read += count;
			}
			ReadOnlySpan<byte> tail = buffer.AsSpan(0, read);
			int begin = 0;
			if (start > 0)
			{
				int newline = tail.IndexOf((byte)'\n');
				if (newline < 0)
				{
					return false;
				}
				begin = newline + 1;
			}
			DateTimeOffset threshold = activeSince.ToUniversalTime() - ClockTolerance;
			int end = tail.Length;
			while (end > begin)
			{
				int lineStart = tail[..end].LastIndexOf((byte)'\n') + 1;
				ReadOnlySpan<byte> line = tail[lineStart..end];
				if (!line.IsEmpty && line[^1] == (byte)'\r')
				{
					line = line[..^1];
				}
				end = lineStart - 1;
				if (line.IsEmpty || line.IndexOf("event_msg"u8) < 0)
				{
					continue;
				}
				bool terminal = line.IndexOf("task_complete"u8) >= 0 || line.IndexOf("turn_aborted"u8) >= 0;
				if (!terminal && line.IndexOf("task_started"u8) < 0)
				{
					continue;
				}
				try
				{
					using JsonDocument document = JsonDocument.Parse(line.ToArray());
					JsonElement root = document.RootElement;
					if (root.ValueKind != JsonValueKind.Object
						|| !root.TryGetProperty("type", out JsonElement type) || type.GetString() != "event_msg"
						|| !root.TryGetProperty("payload", out JsonElement payload) || payload.ValueKind != JsonValueKind.Object
						|| !payload.TryGetProperty("type", out JsonElement payloadType))
					{
						continue;
					}
					string? kind = payloadType.GetString();
					if (kind == "task_started")
					{
						return false;
					}
					if (kind is not ("task_complete" or "turn_aborted"))
					{
						continue;
					}
					return ReadTimestamp(root) is { } timestamp && timestamp >= threshold;
				}
				catch (JsonException)
				{
				}
			}
			return false;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return false;
		}
	}

	private static DateTimeOffset? ReadTimestamp(JsonElement root)
	{
		if (!root.TryGetProperty("timestamp", out JsonElement value) || value.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
			DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset timestamp) ? timestamp : null;
	}
}
