using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using System.Threading.Channels;

namespace Glimbar.App;

internal sealed class LogFileBuffer(string path, int capacity = 2048) : IDisposable
{
	private const long MaximumLogFileBytes = 2 * 1024 * 1024;
	private const int RotationCheckLineCount = 50;
	private readonly Lock _writerLock = new();
	private readonly Channel<string> _lines = Channel.CreateBounded<string>(capacity);
	private StreamWriter? _writer;
	private int _droppedCount;
	private int _linesSinceRotation = RotationCheckLineCount;

	public bool HasPendingLines => _lines.Reader.TryPeek(out _);

	public void Enqueue(string line)
	{
		// TryWrite never blocks. DropWrite would return true even for discarded lines.
		if (!_lines.Writer.TryWrite(line)) Interlocked.Increment(ref _droppedCount);
	}

	public bool Drain(bool flushToDisk = false, string? finalLine = null)
	{
		lock (_writerLock)
		{
			try
			{
				int pending = _lines.Reader.Count;
				if (pending > 0 || finalLine != null)
				{
					StreamWriter writer = GetWriter();
					int dropped = Interlocked.Exchange(ref _droppedCount, 0);
					if (dropped > 0) writer.WriteLine($"({dropped} log lines dropped: too many at once)");
				}
				// Bound each batch so a continuous stream cannot starve a fatal message.
				while (pending-- > 0 && _lines.Reader.TryPeek(out var line))
				{
					GetWriter().WriteLine(line);
					_lines.Reader.TryRead(out _);
					if (++_linesSinceRotation >= RotationCheckLineCount) RotateIfNeeded();
				}
				if (finalLine != null) GetWriter().WriteLine(finalLine);
				_writer?.Flush();
				if (flushToDisk && _writer?.BaseStream is FileStream file) file.Flush(flushToDisk: true);
				return true;
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException)
			{
				Trace.WriteLine($"Cannot write log {path}: {error.Message}");
				if (finalLine != null) Trace.WriteLine(finalLine);
				CloseWriter();
				return false;
			}
		}
	}

	private StreamWriter GetWriter()
	{
		if (_writer != null) return _writer;
		var file = new FileInfo(path);
		file.Directory?.Create();
		var stream = file.Create(FileMode.Append, FileSystemRights.AppendData | FileSystemRights.Synchronize,
			FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None, null);
		return _writer = new StreamWriter(stream, new UTF8Encoding(false));
	}

	private void RotateIfNeeded()
	{
		_linesSinceRotation = 0;
		_writer?.Flush();
		if (new FileInfo(path).Length <= MaximumLogFileBytes) return;
		CloseWriter();
		try { File.Move(path, path + ".old", overwrite: true); }
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			// Leave the current log intact if another process holds the archive open.
			Trace.WriteLine($"Cannot rotate log {path}: {error.Message}");
		}
	}

	private void CloseWriter()
	{
		try { _writer?.Dispose(); }
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Cannot close log {path}: {error.Message}");
		}
		finally { _writer = null; }
	}

	public void Dispose()
	{
		lock (_writerLock) CloseWriter();
	}
}
