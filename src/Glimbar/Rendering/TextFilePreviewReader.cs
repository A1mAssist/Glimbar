using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Glimbar.Rendering;

internal sealed class TextFilePreviewReader(string filePath)
{
	private const int ReadBlockBytes = 1024 * 1024;
	private const long MaxScanBytes = 32L * ReadBlockBytes;
	private const int HeaderBytes = 64 * 1024;
	private const int SessionNameTailBytes = 256 * 1024;
	private const int ActivityLineCharacterLimit = 256 * 1024;
	private const int MaxActivityLineBytes = 768 * 1024;
	private const int MaxCachedSessionNames = 64;

	private static readonly object SessionNameCacheLock = new();
	private static readonly Dictionary<string, SessionNameCacheEntry> SessionNameCache = new(StringComparer.OrdinalIgnoreCase);

	private readonly record struct SessionNameCacheEntry(long Length, long LastWriteTicks, long CreationTicks, string Name);

	private AgentActivityAggregator _activity = new AgentActivityAggregator();

	private long _processedOffset;

	private AgentSummary _headerSummary = AgentSummary.Empty;

	public string Path { get; } = filePath;

	public AgentSummary ReadSummary()
	{
		using FileStream fileStream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		long length = fileStream.Length;
		if (_processedOffset == 0L || length < _processedOffset || length - _processedOffset > MaxScanBytes)
		{
			RebuildSummary(fileStream, length);
		}
		else if (length > _processedOffset)
		{
			IngestAppendedLines(fileStream, length);
		}
		AgentSummary activitySummary = _activity.AgentSummary;
		return activitySummary with
		{
			Title = activitySummary.Title.Length > 0 ? activitySummary.Title : _headerSummary.Title,
			FirstPrompt = _headerSummary.FirstPrompt
		};
	}

	public static string ReadSessionName(string filePath)
	{
		using FileStream fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		long length = fileStream.Length;
		long lastWriteTicks = File.GetLastWriteTimeUtc(filePath).Ticks;
		long creationTicks = File.GetCreationTimeUtc(filePath).Ticks;
		lock (SessionNameCacheLock)
		{
			if (SessionNameCache.TryGetValue(filePath, out SessionNameCacheEntry cached) &&
				cached.Length == length && cached.LastWriteTicks == lastWriteTicks && cached.CreationTicks == creationTicks)
			{
				return cached.Name;
			}
		}
		string sessionName = "";
		if (length != 0L)
		{
			string headerName = ReadNameRange(fileStream, 0, (int)Math.Min(HeaderBytes, length), skipLastLine: true);
			if (length <= HeaderBytes)
			{
				sessionName = headerName;
			}
			else
			{
				long tailOffset = AlignToLineStart(fileStream, Math.Max(HeaderBytes, length - SessionNameTailBytes), length);
				string tailTitle = tailOffset < length
					? ReadTitleRange(fileStream, tailOffset, (int)(length - tailOffset), skipLastLine: false)
					: "";
				sessionName = tailTitle.Length > 0 ? tailTitle : headerName;
			}
		}
		lock (SessionNameCacheLock)
		{
			if (SessionNameCache.Count >= MaxCachedSessionNames && !SessionNameCache.ContainsKey(filePath))
			{
				SessionNameCache.Clear();
			}
			SessionNameCache[filePath] = new SessionNameCacheEntry(length, lastWriteTicks, creationTicks, sessionName);
		}
		return sessionName;
	}

	private static AgentSummary ReadHeader(FileStream stream, long length)
	{
		return SummarizeRange(stream, 0, (int)Math.Min(HeaderBytes, length), skipLastLine: true);
	}

	private static AgentSummary SummarizeRange(FileStream stream, long offset, int count, bool skipLastLine)
	{
		if (count <= 0)
		{
			return AgentSummary.Empty;
		}
		byte[] buffer = ArrayPool<byte>.Shared.Rent(count);
		try
		{
			int bytesRead = ReadIntoBuffer(stream, offset, buffer, count);
			return AgentTranscriptReader.SummarizeUtf8(EnumerateLines(buffer, bytesRead, skipLastLine));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static string ReadTitleRange(FileStream stream, long offset, int count, bool skipLastLine)
	{
		if (count <= 0)
			return "";
		byte[] buffer = ArrayPool<byte>.Shared.Rent(count);
		try
		{
			int bytesRead = ReadIntoBuffer(stream, offset, buffer, count);
			return AgentTranscriptReader.ReadTitleUtf8(EnumerateLines(buffer, bytesRead, skipLastLine));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static string ReadNameRange(FileStream stream, long offset, int count, bool skipLastLine)
	{
		if (count <= 0)
			return "";
		byte[] buffer = ArrayPool<byte>.Shared.Rent(count);
		try
		{
			int bytesRead = ReadIntoBuffer(stream, offset, buffer, count);
			return AgentTranscriptReader.ReadHeaderNameUtf8(EnumerateLines(buffer, bytesRead, skipLastLine));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static long AlignToLineStart(FileStream stream, long offset, long length)
	{
		if (offset <= 0L || offset >= length)
			return offset;
		stream.Seek(offset - 1L, SeekOrigin.Begin);
		if (stream.ReadByte() == '\n')
			return offset;
		Span<byte> buffer = stackalloc byte[4096];
		while (offset < length)
		{
			int count = (int)Math.Min(buffer.Length, length - offset);
			int read = stream.Read(buffer[..count]);
			if (read <= 0)
				break;
			int newline = buffer[..read].IndexOf((byte)'\n');
			if (newline >= 0)
				return offset + newline + 1L;
			offset += read;
		}
		return length;
	}

	private static IEnumerable<ReadOnlyMemory<byte>> EnumerateLines(byte[] buffer, int count, bool skipLastLine)
	{
		ReadOnlyMemory<byte> bytes = new(buffer, 0, count);
		int end = count;
		if (skipLastLine)
		{
			int lastNewline = bytes.Span.LastIndexOf((byte)'\n');
			if (lastNewline >= 0)
				end = lastNewline;
		}
		int start = 0;
		while (start < end)
		{
			int newline = bytes.Span.Slice(start, end - start).IndexOf((byte)'\n');
			int lineLength = newline < 0 ? end - start : newline;
			if (lineLength > 0)
			{
				yield return bytes.Slice(start, lineLength);
			}
			if (newline < 0)
			{
				yield break;
			}
			start += lineLength + 1;
		}
	}

	private void RebuildSummary(FileStream stream, long fileLength)
	{
		_activity = new AgentActivityAggregator();
		_processedOffset = 0L;
		_headerSummary = AgentSummary.Empty;
		if (fileLength != 0L)
		{
			_headerSummary = ReadHeader(stream, fileLength);
			long completeLinesEnd = FindCompleteLinesEnd(stream, fileLength, 0L);
			if (completeLinesEnd != 0L)
			{
				_activity.IngestUtf8(ReadLines(stream, FindRecentActivityStart(stream, completeLinesEnd), completeLinesEnd));
				_processedOffset = completeLinesEnd;
			}
		}
	}

	private void IngestAppendedLines(FileStream stream, long fileLength)
	{
		long completeLinesEnd = FindCompleteLinesEnd(stream, fileLength, _processedOffset);
		if (completeLinesEnd > _processedOffset)
		{
			_activity.IngestUtf8(ReadLines(stream, _processedOffset, completeLinesEnd));
			_processedOffset = completeLinesEnd;
		}
	}

	private static long FindRecentActivityStart(FileStream stream, long fileLength)
	{
		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(ReadBlockBytes, fileLength));
		try
		{
			using var partialLine = new MemoryStream();
			bool oversized = false;
			long blockEnd = fileLength;
			while (blockEnd > 0 && fileLength - blockEnd < MaxScanBytes)
			{
				long blockStart = Math.Max(0L, blockEnd - ReadBlockBytes);
				int blockLength = (int)(blockEnd - blockStart);
				ReadIntoBuffer(stream, blockStart, buffer, blockLength);
				ReadOnlyMemory<byte> blockMemory = buffer.AsMemory(0, blockLength);
				ReadOnlySpan<byte> block = blockMemory.Span;
				int firstNewline = block.IndexOf((byte)10);
				bool foundActivity = false;
				if (firstNewline < 0)
				{
					PrependLineFragment(partialLine, block, ref oversized);
				}
				else
				{
					int lastNewline = block.LastIndexOf((byte)10);
					PrependLineFragment(partialLine, block.Slice(lastNewline + 1), ref oversized);
					foundActivity = BufferedLineHasActivity(partialLine, oversized);
					int lineStart = firstNewline + 1;
					while (!foundActivity && lineStart <= lastNewline)
					{
						int lineEnd = block.Slice(lineStart).IndexOf((byte)10) + lineStart;
						foundActivity = LineHasActivity(blockMemory.Slice(lineStart, lineEnd - lineStart));
						lineStart = lineEnd + 1;
					}
					partialLine.SetLength(0L);
					oversized = false;
					if (blockStart > 0)
					{
						PrependLineFragment(partialLine, block.Slice(0, firstNewline), ref oversized);
					}
					else
					{
						foundActivity |= LineHasActivity(blockMemory.Slice(0, firstNewline));
					}
				}
				if (foundActivity || blockStart == 0L)
				{
					if (blockStart != 0L)
					{
						return blockStart + firstNewline + 1;
					}
					return 0L;
				}
				blockEnd = blockStart;
			}
			return FindNextLineStart(stream, blockEnd, fileLength);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static long FindNextLineStart(FileStream stream, long offset, long fileLength)
	{
		if (offset == 0L)
		{
			return 0L;
		}
		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(ReadBlockBytes, fileLength - offset));
		try
		{
			for (long blockStart = offset; blockStart < fileLength; blockStart += buffer.Length)
			{
				int blockLength = (int)Math.Min(buffer.Length, fileLength - blockStart);
				ReadIntoBuffer(stream, blockStart, buffer, blockLength);
				int newlineIndex = ((ReadOnlySpan<byte>)buffer.AsSpan(0, blockLength)).IndexOf((byte)10);
				if (newlineIndex >= 0)
				{
					return blockStart + newlineIndex + 1;
				}
			}
			return fileLength;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static void PrependLineFragment(MemoryStream line, ReadOnlySpan<byte> fragment, ref bool oversized)
	{
		if (!oversized && fragment.Length != 0)
		{
			if (line.Length + fragment.Length > MaxActivityLineBytes)
			{
				oversized = true;
				line.SetLength(0L);
				return;
			}
			byte[] suffix = line.ToArray();
			line.SetLength(0L);
			line.Write(fragment);
			line.Write(suffix);
		}
	}

	private static bool BufferedLineHasActivity(MemoryStream buffer, bool oversized)
	{
		if (!oversized && buffer.Length > 0)
		{
			return LineHasActivity(new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length));
		}
		return false;
	}

	private static bool LineHasActivity(ReadOnlyMemory<byte> line)
	{
		if (line.IsEmpty || line.Length > MaxActivityLineBytes)
		{
			return false;
		}
		if (line.Length >= ActivityLineCharacterLimit
			&& Encoding.UTF8.GetCharCount(line.Span) >= ActivityLineCharacterLimit)
		{
			return false;
		}
		return AgentTranscriptReader.HasActivity(line);
	}

	private static IEnumerable<ReadOnlyMemory<byte>> ReadLines(FileStream stream, long startOffset, long endOffset)
	{
		if (endOffset <= startOffset)
		{
			yield break;
		}
		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(ReadBlockBytes, endOffset - startOffset));
		try
		{
			using var partialLine = new MemoryStream();
			long offset = startOffset;
			while (offset < endOffset)
			{
				int blockLength = (int)Math.Min(buffer.Length, endOffset - offset);
				ReadIntoBuffer(stream, offset, buffer, blockLength);
				offset += blockLength;
				int lineStart = 0;
				for (int newlineIndex = Array.IndexOf(buffer, (byte)10, 0, blockLength); newlineIndex >= 0; newlineIndex = Array.IndexOf(buffer, (byte)10, lineStart, blockLength - lineStart))
				{
					int lineLength = newlineIndex - lineStart;
					if (partialLine.Length > 0)
					{
						partialLine.Write(buffer, lineStart, lineLength);
						int bufferedLength = (int)partialLine.Length;
						if (bufferedLength > 0)
						{
							yield return new ReadOnlyMemory<byte>(partialLine.GetBuffer(), 0, bufferedLength);
						}
						partialLine.SetLength(0L);
					}
					else if (lineLength > 0)
					{
						yield return new ReadOnlyMemory<byte>(buffer, lineStart, lineLength);
					}
					lineStart = newlineIndex + 1;
					if (lineStart >= blockLength)
					{
						break;
					}
				}
				if (lineStart < blockLength)
				{
					partialLine.Write(buffer, lineStart, blockLength - lineStart);
				}
			}
			if (partialLine.Length > 0)
			{
				yield return new ReadOnlyMemory<byte>(partialLine.GetBuffer(), 0, (int)partialLine.Length);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static long FindCompleteLinesEnd(FileStream stream, long fileLength, long startOffset)
	{
		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(ReadBlockBytes, Math.Max(1L, fileLength - startOffset)));
		try
		{
			long end = fileLength;
			while (end > startOffset && fileLength - end < MaxScanBytes)
			{
				long start = Math.Max(startOffset, end - buffer.Length);
				int count = (int)(end - start);
				ReadIntoBuffer(stream, start, buffer, count);
				int lastNewline = ((ReadOnlySpan<byte>)buffer.AsSpan(0, count)).LastIndexOf((byte)10);
				if (lastNewline >= 0)
				{
					return start + lastNewline + 1;
				}
				end -= buffer.Length;
			}
			return startOffset;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static int ReadIntoBuffer(FileStream stream, long offset, byte[] buffer, int count)
	{
		stream.Seek(offset, SeekOrigin.Begin);
		int totalRead;
		int bytesRead;
		for (totalRead = 0; totalRead < count; totalRead += bytesRead)
		{
			bytesRead = stream.Read(buffer, totalRead, count - totalRead);
			if (bytesRead <= 0)
			{
				break;
			}
		}
		if (totalRead < count)
		{
			Array.Clear(buffer, totalRead, count - totalRead);
		}
		return totalRead;
	}
}
