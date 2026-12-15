using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Glimbar.Core.Clipboard;

public static class MultipartFormDataParser
{
	private const int MaxReadChunk = 65536;
	private const int HeaderSearchLimit = 16384;

	private sealed class PartReader(Stream source) : IDisposable
	{
		private byte[] _buffer = ArrayPool<byte>.Shared.Rent(2 * MaxReadChunk);
		private int _offset;
		private int _end;
		private int _used;

		public ReadOnlySpan<byte> Available => _buffer.AsSpan(_offset, _end - _offset);

		public bool ReadMore()
		{
			if (_offset > 0)
			{
				Available.CopyTo(_buffer);
				_end -= _offset;
				_offset = 0;
			}
			if (_end == _buffer.Length)
			{
				var larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
				Available.CopyTo(larger);
				ReturnBuffer();
				_buffer = larger;
			}
			int count = source.Read(_buffer, _end, Math.Min(MaxReadChunk, _buffer.Length - _end));
			_end += count;
			_used = Math.Max(_used, _end);
			return count > 0;
		}

		private void ReturnBuffer()
		{
			_buffer.AsSpan(0, _used).Clear();
			ArrayPool<byte>.Shared.Return(_buffer);
		}

		public void Dispose() => ReturnBuffer();

		public int FindHeader(ReadOnlySpan<byte> delimiter, string error)
		{
			do
			{
				int at = Available.IndexOf(delimiter);
				if (at >= 0)
					return at;
			}
			while (Available.Length <= HeaderSearchLimit && ReadMore());
			throw new InvalidDataException(error);
		}

		public ReadOnlySpan<byte> Take(int count)
		{
			ReadOnlySpan<byte> chunk = Available[..count];
			_offset += count;
			return chunk;
		}
	}

	public static IReadOnlyList<string> SaveFileParts(Stream source, string boundaryToken, Func<string, Stream?> open, long maxBytes)
	{
		long written = 0;
		using var reader = new PartReader(source);
		byte[] opening = Encoding.ASCII.GetBytes($"--{boundaryToken}");
		byte[] boundary = Encoding.ASCII.GetBytes($"\r\n--{boundaryToken}");
		var saved = new List<string>();
		int start = reader.FindHeader(opening, "no opening boundary");
		reader.Take(start + opening.Length);
		while (true)
		{
			while (reader.Available.Length < 2)
			{
				if (!reader.ReadMore())
					throw new InvalidDataException("truncated after boundary");
			}
			ReadOnlySpan<byte> tail = reader.Take(2);
			if (tail.SequenceEqual("--"u8))
				return saved;
			if (!tail.SequenceEqual("\r\n"u8))
				throw new InvalidDataException("bad boundary tail");

			int end = reader.FindHeader(HttpResponseWriter.HeaderTerminator, "part head too long");
			string? fileName = ExtractFileName(Encoding.UTF8.GetString(reader.Take(end)));
			reader.Take(HttpResponseWriter.HeaderTerminator.Length);
			Stream? target;
			try
			{
				target = fileName is null ? null : open(fileName);
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				throw new InvalidDataException($"cannot save {fileName}", error);
			}
			using (target)
			{
				int next;
				while ((next = reader.Available.IndexOf(boundary)) < 0)
				{
					// Retain a possible split boundary even when skipping an unnamed or rejected file.
					int safe = reader.Available.Length - (boundary.Length - 1);
					if (safe > 0)
						WriteChunk(target, reader.Take(safe), ref written, maxBytes);
					if (!reader.ReadMore())
						throw new InvalidDataException("body ended inside a part");
				}
				WriteChunk(target, reader.Take(next), ref written, maxBytes);
				reader.Take(boundary.Length);
				if (target is not null && fileName is not null)
					saved.Add(fileName);
			}
		}
	}

	private static void WriteChunk(Stream? target, ReadOnlySpan<byte> chunk, ref long bytesWritten, long maxBytes)
	{
		if (target is null)
			return;
		bytesWritten += chunk.Length;
		if (bytesWritten > maxBytes)
			throw new InvalidDataException("file too large");
		target.Write(chunk);
	}

	public static string? ExtractFileName(string partHeaders)
	{
		const string field = "filename=";
		int start = partHeaders.IndexOf(field, StringComparison.OrdinalIgnoreCase);
		if (start < 0)
			return null;
		string name = partHeaders[(start + field.Length)..];
		if (name.StartsWith('"'))
		{
			int quote = name.IndexOf('"', 1);
			name = quote < 0 ? name[1..] : name[1..quote];
		}
		else
		{
			int end = name.IndexOfAny([';', '\r', '\n']);
			if (end >= 0)
				name = name[..end];
		}
		string safeName = SanitizeFileName(name);
		return safeName.Length == 0 ? null : safeName;
	}

	public static string SanitizeFileName(string fileName)
	{
		string path = fileName.Replace('\\', '/');
		var result = new StringBuilder();
		foreach (char character in path[(path.LastIndexOf('/') + 1)..].Trim())
			result.Append(character is < ' ' or '"' or '*' or ':' or '<' or '>' or '?' or '|' ? '_' : character);
		string name = result.ToString().Trim('.', ' ');
		if (name.Length > 120)
			name = name[^120..];
		string stem = name.Split('.')[0].ToUpperInvariant();
		if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3])))
			return "";
		return name;
	}
}
