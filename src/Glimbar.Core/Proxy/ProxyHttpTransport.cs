using System;
using System.Buffers;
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
		CancellationToken cancellationToken) =>
		SendAsync(client, connection, method, path, jsonBody, timeoutMs, cancellationToken,
			static (status, body) => new ProxyHttpResponse(status, Encoding.UTF8.GetString(body.Span)));

	// The response memory belongs to the pool and is valid only during the synchronous decode call.
	public static Task<T> SendAsync<T>(
		HttpClient client,
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken,
		Func<int, ReadOnlyMemory<byte>, T> decode)
	{
		return connection.Transport == ProxyTransport.NamedPipe
			? SendPipeAsync(connection, method, path, jsonBody, timeoutMs, cancellationToken, decode)
			: SendHttpAsync(client, connection, method, path, jsonBody, timeoutMs, cancellationToken, decode);
	}

	private static async Task<T> SendHttpAsync<T>(
		HttpClient client,
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken,
		Func<int, ReadOnlyMemory<byte>, T> decode)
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
		await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
		return await ReadLimitedAsync(stream, (int)response.StatusCode, decode, timeout.Token).ConfigureAwait(false);
	}

	private static async Task<T> SendPipeAsync<T>(
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody,
		int timeoutMs,
		CancellationToken cancellationToken,
		Func<int, ReadOnlyMemory<byte>, T> decode)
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
			ArrayPool<byte>.Shared.Return(requestBytes, clearArray: connection.Secret.Length != 0);
		}

		return await ReadLimitedAsync(pipe, null, decode, timeout.Token).ConfigureAwait(false);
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

	private static T ParseResponse<T>(Memory<byte> bytes, Func<int, ReadOnlyMemory<byte>, T> decode)
	{
		int headerEnd = bytes.Span.IndexOf("\r\n\r\n"u8);
		if (headerEnd < 0)
			throw new IOException("Proxy controller closed the pipe before sending a response.");
		ReadOnlySpan<byte> headers = bytes.Span[..headerEnd];
		int firstLineEnd = headers.IndexOf((byte)'\n');
		var status = TrimAscii(firstLineEnd < 0 ? headers : headers[..firstLineEnd]);
		int space = status.IndexOf((byte)' ');
		var code = TrimAscii(status[(space + 1)..]);
		int end = code.IndexOf((byte)' ');
		if (space < 0 || !int.TryParse(end < 0 ? code : code[..end], out int statusCode))
			throw new IOException("Proxy controller returned an invalid status line.");

		bool chunked = false;
		int contentLength = -1;
		foreach (Range range in headers.Split((byte)'\n'))
		{
			var line = headers[range];
			int colon = line.IndexOf((byte)':');
			if (colon <= 0) continue;
			var name = TrimAscii(line[..colon]);
			var value = TrimAscii(line[(colon + 1)..]);
			if (Ascii.EqualsIgnoreCase(name, "Transfer-Encoding"u8))
			{
				foreach (Range part in value.Split((byte)','))
					if (Ascii.EqualsIgnoreCase(TrimAscii(value[part]), "chunked"u8)) chunked = true;
			}
			else if (Ascii.EqualsIgnoreCase(name, "Content-Length"u8) && int.TryParse(value, out int length))
				contentLength = length;
		}

		Memory<byte> body = bytes[(headerEnd + 4)..];
		if (chunked)
			body = body[..DecodeChunked(body.Span)];
		else if (contentLength >= 0)
		{
			if (contentLength > body.Length) throw new InvalidDataException("Truncated proxy response.");
			body = body[..contentLength];
		}
		return decode(statusCode, body);
	}

	private static int DecodeChunked(Span<byte> body)
	{
		// Moving each payload left in-place also keeps split UTF-8 characters intact.
		int written = 0;
		int cursor = 0;
		while (cursor < body.Length)
		{
			int lineEnd = body[cursor..].IndexOf((byte)'\n');
			if (lineEnd < 0 || !TryParseChunkSize(body.Slice(cursor, lineEnd), out int size))
				break;
			if (size == 0) return written;
			cursor += lineEnd + 1;
			if (size > body.Length - cursor) break;
			body.Slice(cursor, size).CopyTo(body[written..]);
			written += size;
			cursor += size;
			if (cursor < body.Length && body[cursor] == '\r') cursor++;
			if (cursor >= body.Length || body[cursor++] != '\n') break;
		}
		throw new InvalidDataException("Invalid chunked proxy response.");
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

	private static async Task<T> ReadLimitedAsync<T>(Stream stream, int? statusCode,
		Func<int, ReadOnlyMemory<byte>, T> decode, CancellationToken cancellationToken)
	{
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
				if (total + read > MaxResponseBytes || (statusCode is null && total + read == MaxResponseBytes))
					throw new InvalidDataException("Proxy controller response was too large.");
				total += read;
			}
			var bytes = buffer.AsMemory(0, total);
			return statusCode is { } status ? decode(status, bytes) : ParseResponse(bytes, decode);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}
}
