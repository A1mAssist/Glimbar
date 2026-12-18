using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Glimbar.Core.Proxy;

public sealed record ProxyHttpResponse(int StatusCode, string Body);

public static class ProxyHttpTransport
{
	private const int MaxResponseBytes = 5 * 1024 * 1024;

	public static Task<ProxyHttpResponse> SendAsync(
		HttpClient client,
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken)
	{
		return connection.Transport == ProxyTransport.NamedPipe
			? SendPipeAsync(connection, method, path, jsonBody, timeoutMs, cancellationToken)
			: SendHttpAsync(client, connection, method, path, jsonBody, timeoutMs, cancellationToken);
	}

	private static async Task<ProxyHttpResponse> SendHttpAsync(
		HttpClient client,
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(timeoutMs);
		using HttpRequestMessage request = new(method, connection.Address.TrimEnd('/') + path);
		if (connection.Secret.Length > 0)
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.Secret);
		if (jsonBody is not null)
			request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await client.SendAsync(
			request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
		string body = await ReadLimitedAsync(response.Content, timeout.Token).ConfigureAwait(false);
		return new((int)response.StatusCode, body);
	}

	private static async Task<ProxyHttpResponse> SendPipeAsync(
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(timeoutMs);
		using NamedPipeClientStream pipe = new(".", connection.Address,
			PipeDirection.InOut, PipeOptions.Asynchronous);
		await pipe.ConnectAsync(Math.Min(timeoutMs, 1800), timeout.Token).ConfigureAwait(false);

		int bodyLength = jsonBody is null ? 0 : Encoding.UTF8.GetByteCount(jsonBody);
		byte[] requestBytes = ArrayPool<byte>.Shared.Rent(256 + method.Method.Length + path.Length + connection.Secret.Length + bodyLength);
		try
		{
			int requestLength = BuildPipeRequest(requestBytes, connection, method, path, jsonBody, bodyLength);
			await pipe.WriteAsync(requestBytes.AsMemory(0, requestLength), timeout.Token).ConfigureAwait(false);
			await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(requestBytes);
		}

		byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
		int total = 0;
		try
		{
			while (total < MaxResponseBytes)
			{
				if (total == buffer.Length)
				{
					int size = Math.Min(MaxResponseBytes + 8192, buffer.Length * 2);
					byte[] grown = ArrayPool<byte>.Shared.Rent(size);
					Buffer.BlockCopy(buffer, 0, grown, 0, total);
					ArrayPool<byte>.Shared.Return(buffer);
					buffer = grown;
				}
				int read = await pipe.ReadAsync(buffer.AsMemory(total, buffer.Length - total), timeout.Token).ConfigureAwait(false);
				if (read == 0)
					break;
				total += read;
			}
			if (total >= MaxResponseBytes)
				throw new InvalidDataException("Proxy controller response was too large.");
			return ParseResponse(buffer.AsSpan(0, total));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static int BuildPipeRequest(
		Span<byte> destination,
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int bodyLength)
	{
		int offset = AppendAscii(destination, 0, method.Method);
		destination[offset++] = (byte)' ';
		offset = AppendAscii(destination, offset, path);
		offset = AppendAscii(destination, offset, " HTTP/1.1\r\nHost: localhost\r\nAccept: application/json\r\nConnection: close\r\n");
		if (connection.Secret.Length > 0)
		{
			offset = AppendAscii(destination, offset, "Authorization: Bearer ");
			foreach (char character in connection.Secret)
			{
				if (character is '\r' or '\n')
					continue;
				destination[offset++] = character <= 127 ? (byte)character : (byte)'?';
			}
			destination[offset++] = (byte)'\r';
			destination[offset++] = (byte)'\n';
		}
		if (jsonBody is not null)
		{
			offset = AppendAscii(destination, offset, "Content-Type: application/json\r\nContent-Length: ");
			Span<char> number = stackalloc char[16];
			bodyLength.TryFormat(number, out int length, default, CultureInfo.InvariantCulture);
			offset = AppendAscii(destination, offset, number[..length]);
			destination[offset++] = (byte)'\r';
			destination[offset++] = (byte)'\n';
			destination[offset++] = (byte)'\r';
			destination[offset++] = (byte)'\n';
			Encoding.UTF8.GetBytes(jsonBody, destination[offset..]);
			return offset + bodyLength;
		}
		destination[offset++] = (byte)'\r';
		destination[offset++] = (byte)'\n';
		return offset;
	}

	private static int AppendAscii(Span<byte> destination, int offset, string value) =>
		offset + Encoding.ASCII.GetBytes(value, destination[offset..]);

	private static int AppendAscii(Span<byte> destination, int offset, ReadOnlySpan<char> value) =>
		offset + Encoding.ASCII.GetBytes(value, destination[offset..]);

	private static ProxyHttpResponse ParseResponse(ReadOnlySpan<byte> bytes)
	{
		int headerEnd = FindHeaderEnd(bytes);
		if (headerEnd < 0)
			throw new IOException("Proxy controller closed the pipe before sending a response.");
		ReadOnlySpan<byte> headerBytes = bytes[..headerEnd];
		int firstLineEnd = headerBytes.IndexOf((byte)'\n');
		ReadOnlySpan<byte> statusLine = firstLineEnd >= 0 ? headerBytes[..firstLineEnd] : headerBytes;
		if (statusLine.EndsWith("\r"u8))
			statusLine = statusLine[..^1];
		if (statusLine.IsEmpty)
			throw new IOException("Proxy controller response had no status line.");
		string[] statusParts = Encoding.ASCII.GetString(statusLine).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (statusParts.Length < 2 || !int.TryParse(statusParts[1], out int statusCode))
			throw new IOException("Proxy controller returned an invalid status line.");

		string? transferEncoding = null;
		string? lengthText = null;
		int cursor = firstLineEnd >= 0 ? firstLineEnd + 1 : headerBytes.Length;
		while (cursor < headerBytes.Length)
		{
			ReadOnlySpan<byte> remaining = headerBytes[cursor..];
			int relativeEnd = remaining.IndexOf((byte)'\n');
			int lineEnd = relativeEnd >= 0 ? cursor + relativeEnd : headerBytes.Length;
			ReadOnlySpan<byte> line = headerBytes[cursor..lineEnd];
			if (line.EndsWith("\r"u8))
				line = line[..^1];
			int colon = line.IndexOf((byte)':');
			if (colon > 0)
			{
				string name = Encoding.ASCII.GetString(line[..colon]).Trim();
				string value = Encoding.ASCII.GetString(line[(colon + 1)..]).Trim();
				if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
					transferEncoding = value;
				else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
					lengthText = value;
			}
			cursor = lineEnd + 1;
		}

		int bodyStart = Math.Min(bytes.Length, headerEnd + 4);
		ReadOnlySpan<byte> body = bytes[bodyStart..];
		if (transferEncoding is not null && transferEncoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
			return new(statusCode, DecodeChunked(body));
		if (lengthText is not null && int.TryParse(lengthText, out int contentLength)
			&& contentLength >= 0 && contentLength < body.Length)
		{
			body = body[..contentLength];
		}
		return new(statusCode, Encoding.UTF8.GetString(body));
	}

	private static int FindHeaderEnd(ReadOnlySpan<byte> bytes)
	{
		for (int index = 0; index + 3 < bytes.Length; index++)
		{
			if (bytes[index] == '\r' && bytes[index + 1] == '\n'
				&& bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
				return index;
		}
		return -1;
	}

	private static string DecodeChunked(ReadOnlySpan<byte> body)
	{
		byte[] output = ArrayPool<byte>.Shared.Rent(Math.Max(1, body.Length));
		int written = 0;
		int cursor = 0;
		try
		{
			while (cursor < body.Length)
			{
				int relativeLineEnd = body[cursor..].IndexOf((byte)'\n');
				if (relativeLineEnd < 0)
					break;
				int lineEnd = cursor + relativeLineEnd;
				if (!TryParseChunkSize(body[cursor..lineEnd], out int size) || size == 0)
					break;
				cursor = lineEnd + 1;
				int available = Math.Min(size, body.Length - cursor);
				body.Slice(cursor, available).CopyTo(output.AsSpan(written));
				written += available;
				cursor += size;
				if (cursor < body.Length && body[cursor] == '\r')
					cursor++;
				if (cursor < body.Length && body[cursor] == '\n')
					cursor++;
			}
			return Encoding.UTF8.GetString(output, 0, written);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(output);
		}
	}

	private static bool TryParseChunkSize(ReadOnlySpan<byte> line, out int size)
	{
		size = 0;
		line = TrimAscii(line);
		int semicolon = line.IndexOf((byte)';');
		if (semicolon >= 0)
			line = TrimAscii(line[..semicolon]);
		if (line.IsEmpty)
			return false;
		long value = 0;
		foreach (byte character in line)
		{
			int digit = character switch
			{
				>= (byte)'0' and <= (byte)'9' => character - (byte)'0',
				>= (byte)'a' and <= (byte)'f' => character - (byte)'a' + 10,
				>= (byte)'A' and <= (byte)'F' => character - (byte)'A' + 10,
				_ => -1
			};
			if (digit < 0)
				return false;
			value = value * 16 + digit;
			if (value > int.MaxValue)
				return false;
		}
		size = (int)value;
		return true;
	}

	private static ReadOnlySpan<byte> TrimAscii(ReadOnlySpan<byte> value)
	{
		int start = 0;
		int end = value.Length;
		while (start < end && IsAsciiWhitespace(value[start]))
			start++;
		while (end > start && IsAsciiWhitespace(value[end - 1]))
			end--;
		return value[start..end];
	}

	private static bool IsAsciiWhitespace(byte value) =>
		value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x0B or 0x0C;

	private static async Task<string> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
	{
		await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
		byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
		int total = 0;
		try
		{
			while (true)
			{
				if (total == buffer.Length)
				{
					int size = Math.Min(MaxResponseBytes + 8192, buffer.Length * 2);
					byte[] grown = ArrayPool<byte>.Shared.Rent(size);
					Buffer.BlockCopy(buffer, 0, grown, 0, total);
					ArrayPool<byte>.Shared.Return(buffer);
					buffer = grown;
				}
				int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken).ConfigureAwait(false);
				if (read == 0)
					break;
				if (total + read > MaxResponseBytes)
					throw new InvalidDataException("Proxy controller response was too large.");
				total += read;
			}
			return Encoding.UTF8.GetString(buffer, 0, total);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}
}
