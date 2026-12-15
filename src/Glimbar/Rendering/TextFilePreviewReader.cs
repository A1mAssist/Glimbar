using System;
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
		if (length == 0L)
		{
			return "";
		}
		AgentSummary headerSummary = ReadHeader(fileStream, length);
		if (length <= HeaderBytes)
		{
			return headerSummary.Name;
		}
		long tailOffset = Math.Max(HeaderBytes, length - SessionNameTailBytes);
		AgentSummary tailSummary = AgentTranscriptReader.Summarize(DecodeLines(ReadRange(fileStream, tailOffset, (int)(length - tailOffset)), false));
		return (tailSummary.Title.Length > 0) ? tailSummary.Title : headerSummary.Name;
	}

	private static AgentSummary ReadHeader(FileStream stream, long length)
	{
		var header = ReadRange(stream, 0, (int)Math.Min(HeaderBytes, length));
		return AgentTranscriptReader.Summarize(DecodeLines(header, skipLastLine: true));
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
				_activity.Ingest(ReadLines(stream, FindRecentActivityStart(stream, completeLinesEnd), completeLinesEnd));
				_processedOffset = completeLinesEnd;
			}
		}
	}

	private void IngestAppendedLines(FileStream stream, long fileLength)
	{
		long completeLinesEnd = FindCompleteLinesEnd(stream, fileLength, _processedOffset);
		if (completeLinesEnd > _processedOffset)
		{
			_activity.Ingest(ReadLines(stream, _processedOffset, completeLinesEnd));
			_processedOffset = completeLinesEnd;
		}
	}

	private static long FindRecentActivityStart(FileStream stream, long fileLength)
	{
		byte[] buffer = new byte[(int)Math.Min(ReadBlockBytes, fileLength)];
		using var partialLine = new MemoryStream();
		bool oversized = false;
		long blockEnd = fileLength;
		while (blockEnd > 0 && fileLength - blockEnd < MaxScanBytes)
		{
			long blockStart = Math.Max(0L, blockEnd - ReadBlockBytes);
			int blockLength = (int)(blockEnd - blockStart);
			ReadIntoBuffer(stream, blockStart, buffer, blockLength);
			ReadOnlySpan<byte> block = buffer.AsSpan(0, blockLength);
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
					foundActivity = LineHasActivity(block.Slice(lineStart, lineEnd - lineStart));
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
					foundActivity |= LineHasActivity(block.Slice(0, firstNewline));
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

	private static long FindNextLineStart(FileStream stream, long offset, long fileLength)
	{
		if (offset == 0L)
		{
			return 0L;
		}
		byte[] buffer = new byte[(int)Math.Min(ReadBlockBytes, fileLength - offset)];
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
			return LineHasActivity(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
		}
		return false;
	}

	private static bool LineHasActivity(ReadOnlySpan<byte> line)
	{
		if (line.Length == 0 || line.Length > MaxActivityLineBytes)
		{
			return false;
		}
		string text = Encoding.UTF8.GetString(line);
		return text.Length < ActivityLineCharacterLimit && AgentTranscriptReader.HasActivity(text);
	}

	private static IEnumerable<string> ReadLines(FileStream stream, long startOffset, long endOffset)
	{
		if (endOffset <= startOffset)
		{
			yield break;
		}
		byte[] buffer = new byte[(int)Math.Min(ReadBlockBytes, endOffset - startOffset)];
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
				string line;
				if (partialLine.Length > 0)
				{
					partialLine.Write(buffer, lineStart, newlineIndex - lineStart);
					line = Encoding.UTF8.GetString(partialLine.GetBuffer(), 0, (int)partialLine.Length);
					partialLine.SetLength(0L);
				}
				else
				{
					line = Encoding.UTF8.GetString(buffer, lineStart, newlineIndex - lineStart);
				}
				lineStart = newlineIndex + 1;
				if (line.Length > 0)
				{
					yield return line;
				}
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
			yield return Encoding.UTF8.GetString(partialLine.GetBuffer(), 0, (int)partialLine.Length);
		}
	}

	private static long FindCompleteLinesEnd(FileStream stream, long fileLength, long startOffset)
	{
		byte[] buffer = new byte[(int)Math.Min(ReadBlockBytes, Math.Max(1L, fileLength - startOffset))];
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

	private static string[] DecodeLines(byte[] bytes, bool skipLastLine)
	{
		string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
		if (!skipLastLine || lines.Length <= 1)
		{
			return lines;
		}
		return lines[..^1];
	}

	private static byte[] ReadRange(FileStream stream, long offset, int count)
	{
		byte[] bytes = new byte[count];
		int bytesRead = ReadIntoBuffer(stream, offset, bytes, count);
		if (bytesRead != count)
		{
			return bytes[..bytesRead];
		}
		return bytes;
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
