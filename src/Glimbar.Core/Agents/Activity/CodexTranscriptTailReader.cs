using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Glimbar.Core.Agents.Activity;

// Keeps a small per-file tail state so a growing transcript is read incrementally
// instead of re-reading and re-parsing its last 256 KB on every change.
public sealed class CodexTranscriptTailReader
{
	public const int MaxTailBytes = 256 * 1024;
	private const int TailSampleBytes = 32;
	private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);
	private readonly Dictionary<string, FileState> _states = new(StringComparer.OrdinalIgnoreCase);

	public bool HasFinishedTurn(string path, long length, long modifiedTicks, DateTimeOffset activeSince)
	{
		if (string.IsNullOrEmpty(path) || length <= 0)
			return false;
		try
		{
			if (_states.TryGetValue(path, out FileState? cached) && cached.Initialized
				&& cached.StampLength == length && cached.StampModifiedTicks == modifiedTicks)
			{
				return Evaluate(cached, activeSince);
			}
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long actualLength = stream.Length;
			if (actualLength <= 0)
			{
				_states.Remove(path);
				return false;
			}
			if (cached is null)
			{
				if (_states.Count >= 64)
					_states.Clear();
				cached = new FileState();
				_states[path] = cached;
			}
			Refresh(cached, stream, actualLength, length, modifiedTicks);
			return Evaluate(cached, activeSince);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			_states.Remove(path);
			return false;
		}
	}

	private static void Refresh(FileState state, FileStream stream, long actualLength, long stampLength, long modifiedTicks)
	{
		long previousLength = state.CurrentLength;
		bool append = state.Initialized && actualLength > previousLength && actualLength - previousLength <= MaxTailBytes
			&& SampleMatches(state, stream);
		if (!append)
		{
			Reset(state);
			ScanTail(state, stream, actualLength);
		}
		else
		{
			AppendChunk(state, stream, previousLength, actualLength);
		}
		state.CurrentLength = actualLength;
		FinishPending(state, actualLength);
		CaptureSample(state, stream, actualLength);
		state.StampLength = stampLength;
		state.StampModifiedTicks = modifiedTicks;
		state.Initialized = true;
	}

	private static bool SampleMatches(FileState state, FileStream stream)
	{
		int sampleLength = state.Sample.Length;
		if (sampleLength == 0)
			return state.CurrentLength == 0;
		if (state.CurrentLength < sampleLength)
			return false;
		byte[] current = ArrayPool<byte>.Shared.Rent(sampleLength);
		try
		{
			int read = ReadFully(stream, state.CurrentLength - sampleLength, current, sampleLength);
			return read == sampleLength && current.AsSpan(0, sampleLength).SequenceEqual(state.Sample);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(current);
		}
	}

	private static void CaptureSample(FileState state, FileStream stream, long length)
	{
		int sampleLength = (int)Math.Min(TailSampleBytes, length);
		if (sampleLength <= 0)
		{
			state.Sample = Array.Empty<byte>();
			return;
		}
		byte[] sample = new byte[sampleLength];
		int read = ReadFully(stream, length - sampleLength, sample, sampleLength);
		state.Sample = read == sampleLength ? sample : Array.Empty<byte>();
	}

	private static void Reset(FileState state)
	{
		state.HasEvent = false;
		state.EventIsStart = false;
		state.EventHasTimestamp = false;
		state.EventTimestamp = default;
		state.EventLineStart = -1;
		state.PendingStart = -1;
		state.PendingLength = 0;
		state.PendingOversized = false;
		state.PendingHasEvent = false;
		state.PendingEventIsStart = false;
		state.PendingEventHasTimestamp = false;
		state.PendingEventTimestamp = default;
		state.CurrentLength = 0;
		state.Initialized = false;
	}

	private static void ScanTail(FileState state, FileStream stream, long length)
	{
		long windowStart = length > MaxTailBytes ? length - MaxTailBytes : 0;
		int readLength = (int)(length - windowStart);
		byte[] buffer = ArrayPool<byte>.Shared.Rent(readLength);
		try
		{
			int read = ReadFully(stream, windowStart, buffer, readLength);
			if (read <= 0)
				return;
			ReadOnlySpan<byte> span = buffer.AsSpan(0, read);
			long chunkStart = windowStart;
			if (windowStart > 0)
			{
				int newline = span.IndexOf((byte)'\n');
				if (newline < 0)
				{
					// The whole tail is part of a line that began before the window.
					state.PendingStart = windowStart;
					state.PendingOversized = true;
					state.PendingLength = 0;
					return;
				}
				span = span[(newline + 1)..];
				chunkStart = windowStart + newline + 1;
			}
			ProcessChunk(state, span, chunkStart, windowStart);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static void AppendChunk(FileState state, FileStream stream, long from, long length)
	{
		int readLength = (int)(length - from);
		if (readLength <= 0)
			return;
		byte[] buffer = ArrayPool<byte>.Shared.Rent(readLength);
		try
		{
			int read = ReadFully(stream, from, buffer, readLength);
			if (read <= 0)
				return;
			long windowStart = length > MaxTailBytes ? length - MaxTailBytes : 0;
			ProcessChunk(state, buffer.AsSpan(0, read), from, windowStart);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static void ProcessChunk(FileState state, ReadOnlySpan<byte> chunk, long chunkStart, long windowStart)
	{
		int index = 0;
		while (index < chunk.Length)
		{
			int newlineOffset = chunk[index..].IndexOf((byte)'\n');
			if (newlineOffset < 0)
			{
				AppendPending(state, chunk[index..], chunkStart + index, windowStart);
				return;
			}
			int newline = index + newlineOffset;
			if (state.PendingStart >= 0)
			{
				long lineStart = state.PendingStart;
				if (!state.PendingOversized)
				{
					int extra = newline - index;
					int total = state.PendingLength + extra;
					if (total > MaxTailBytes)
					{
						state.PendingOversized = true;
						state.PendingLength = 0;
					}
					else
					{
						EnsurePendingCapacity(state, total);
						if (extra > 0)
							chunk.Slice(index, extra).CopyTo(state.Pending.AsSpan(state.PendingLength));
						state.PendingLength = total;
						EvaluateLine(state, state.Pending.AsSpan(0, total), lineStart, windowStart);
					}
				}
				ClearPending(state);
			}
			else
			{
				EvaluateLine(state, chunk[index..newline], chunkStart + index, windowStart);
			}
			index = newline + 1;
			if (index < chunk.Length)
			{
				state.PendingStart = chunkStart + index;
				state.PendingLength = 0;
				state.PendingOversized = false;
			}
		}
	}

	private static void AppendPending(FileState state, ReadOnlySpan<byte> bytes, long start, long windowStart)
	{
		if (bytes.IsEmpty)
			return;
		if (state.PendingStart < 0)
		{
			state.PendingStart = start;
			state.PendingLength = 0;
			state.PendingOversized = false;
		}
		if (state.PendingOversized)
			return;
		if ((windowStart > 0 && state.PendingStart <= windowStart) || state.PendingLength + bytes.Length > MaxTailBytes)
		{
			state.PendingOversized = true;
			state.PendingLength = 0;
			return;
		}
		EnsurePendingCapacity(state, state.PendingLength + bytes.Length);
		bytes.CopyTo(state.Pending.AsSpan(state.PendingLength));
		state.PendingLength += bytes.Length;
	}

	private static void EnsurePendingCapacity(FileState state, int needed)
	{
		if (state.Pending.Length >= needed)
			return;
		int size = Math.Max(needed, Math.Min(MaxTailBytes, Math.Max(256, state.Pending.Length * 2)));
		byte[] grown = new byte[size];
		if (state.PendingLength > 0)
			Buffer.BlockCopy(state.Pending, 0, grown, 0, state.PendingLength);
		state.Pending = grown;
	}

	private static void ClearPending(FileState state)
	{
		state.PendingStart = -1;
		state.PendingLength = 0;
		state.PendingOversized = false;
	}

	private static void FinishPending(FileState state, long length)
	{
		if (state.PendingStart < 0)
		{
			state.PendingHasEvent = false;
			return;
		}
		long windowStart = length > MaxTailBytes ? length - MaxTailBytes : 0;
		if (windowStart > 0 && state.PendingStart <= windowStart)
		{
			state.PendingOversized = true;
			state.PendingLength = 0;
		}
		if (state.PendingOversized || state.PendingLength <= 0)
		{
			state.PendingHasEvent = false;
			return;
		}
		state.PendingHasEvent = TryReadTerminalEvent(state.Pending.AsSpan(0, state.PendingLength),
			out state.PendingEventIsStart, out state.PendingEventHasTimestamp, out state.PendingEventTimestamp);
	}

	private static void EvaluateLine(FileState state, ReadOnlySpan<byte> line, long lineStart, long windowStart)
	{
		if (windowStart > 0 && lineStart <= windowStart)
			return;
		if (!TryReadTerminalEvent(line, out bool isStart, out bool hasTimestamp, out DateTimeOffset timestamp))
			return;
		state.HasEvent = true;
		state.EventIsStart = isStart;
		state.EventHasTimestamp = hasTimestamp;
		state.EventTimestamp = timestamp;
		state.EventLineStart = lineStart;
	}

	private static bool Evaluate(FileState state, DateTimeOffset activeSince)
	{
		long windowStart = state.CurrentLength > MaxTailBytes ? state.CurrentLength - MaxTailBytes : 0;
		bool found = false;
		bool isStart = false;
		bool hasTimestamp = false;
		DateTimeOffset timestamp = default;
		if (state.PendingStart >= 0 && state.PendingHasEvent && (windowStart == 0 || state.PendingStart > windowStart))
		{
			found = true;
			isStart = state.PendingEventIsStart;
			hasTimestamp = state.PendingEventHasTimestamp;
			timestamp = state.PendingEventTimestamp;
		}
		if (!found && state.HasEvent && (windowStart == 0 || state.EventLineStart > windowStart))
		{
			found = true;
			isStart = state.EventIsStart;
			hasTimestamp = state.EventHasTimestamp;
			timestamp = state.EventTimestamp;
		}
		if (!found || isStart)
			return false;
		return hasTimestamp && timestamp >= activeSince.ToUniversalTime() - ClockTolerance;
	}

	private static bool TryReadTerminalEvent(ReadOnlySpan<byte> line, out bool isStart, out bool hasTimestamp, out DateTimeOffset timestamp)
	{
		isStart = false;
		hasTimestamp = false;
		timestamp = default;
		if (!line.IsEmpty && line[^1] == (byte)'\r')
			line = line[..^1];
		if (line.IsEmpty || line.IndexOf("event_msg"u8) < 0)
			return false;
		bool terminal = line.IndexOf("task_complete"u8) >= 0 || line.IndexOf("turn_aborted"u8) >= 0;
		if (!terminal && line.IndexOf("task_started"u8) < 0)
			return false;
		try
		{
			using JsonDocument document = JsonDocument.Parse(line.ToArray());
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String || type.GetString() != "event_msg"
				|| !root.TryGetProperty("payload", out JsonElement payload) || payload.ValueKind != JsonValueKind.Object
				|| !payload.TryGetProperty("type", out JsonElement payloadType) || payloadType.ValueKind != JsonValueKind.String)
			{
				return false;
			}
			string? kind = payloadType.GetString();
			if (kind == "task_started")
			{
				isStart = true;
				return true;
			}
			if (kind is not ("task_complete" or "turn_aborted"))
				return false;
			if (ReadTimestamp(root) is { } value)
			{
				hasTimestamp = true;
				timestamp = value;
			}
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private static DateTimeOffset? ReadTimestamp(JsonElement root)
	{
		if (!root.TryGetProperty("timestamp", out JsonElement value) || value.ValueKind != JsonValueKind.String)
			return null;
		return DateTimeOffset.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture,
			System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out DateTimeOffset timestamp)
			? timestamp : null;
	}

	private static int ReadFully(FileStream stream, long offset, byte[] buffer, int count)
	{
		stream.Seek(offset, SeekOrigin.Begin);
		int total = 0;
		while (total < count)
		{
			int read = stream.Read(buffer, total, count - total);
			if (read <= 0)
				break;
			total += read;
		}
		return total;
	}

	private sealed class FileState
	{
		public bool Initialized;
		public long StampLength;
		public long StampModifiedTicks;
		public long CurrentLength;
		public bool HasEvent;
		public bool EventIsStart;
		public bool EventHasTimestamp;
		public DateTimeOffset EventTimestamp;
		public long EventLineStart = -1;
		public long PendingStart = -1;
		public byte[] Pending = Array.Empty<byte>();
		public int PendingLength;
		public bool PendingOversized;
		public byte[] Sample = Array.Empty<byte>();
		public bool PendingHasEvent;
		public bool PendingEventIsStart;
		public bool PendingEventHasTimestamp;
		public DateTimeOffset PendingEventTimestamp;
	}
}
