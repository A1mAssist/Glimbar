using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Headers;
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

		byte[] requestBytes = BuildPipeRequest(connection, method, path, jsonBody);
		await pipe.WriteAsync(requestBytes, timeout.Token).ConfigureAwait(false);
		await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);

		using MemoryStream received = new();
		byte[] buffer = new byte[8192];
		while (received.Length < MaxResponseBytes)
		{
			int read = await pipe.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
			if (read == 0)
				break;
			received.Write(buffer, 0, read);
		}
		if (received.Length >= MaxResponseBytes)
			throw new InvalidDataException("Proxy controller response was too large.");
		return ParseResponse(received.ToArray());
	}

	private static byte[] BuildPipeRequest(
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? jsonBody)
	{
		byte[]? body = jsonBody is null ? null : Encoding.UTF8.GetBytes(jsonBody);
		StringBuilder head = new();
		head.Append(method.Method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
		head.Append("Host: localhost\r\n");
		head.Append("Accept: application/json\r\n");
		head.Append("Connection: close\r\n");
		string secret = connection.Secret.Replace("\r", "", StringComparison.Ordinal)
			.Replace("\n", "", StringComparison.Ordinal);
		if (secret.Length > 0)
			head.Append("Authorization: Bearer ").Append(secret).Append("\r\n");
		if (body is not null)
		{
			head.Append("Content-Type: application/json\r\n");
			head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
		}
		head.Append("\r\n");
		byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
		if (body is null)
			return headBytes;
		byte[] request = new byte[headBytes.Length + body.Length];
		Buffer.BlockCopy(headBytes, 0, request, 0, headBytes.Length);
		Buffer.BlockCopy(body, 0, request, headBytes.Length, body.Length);
		return request;
	}

	private static ProxyHttpResponse ParseResponse(byte[] bytes)
	{
		int headerEnd = FindHeaderEnd(bytes);
		if (headerEnd < 0)
			throw new IOException("Proxy controller closed the pipe before sending a response.");
		string headerText = Encoding.ASCII.GetString(bytes, 0, headerEnd);
		string[] lines = headerText.Split(["\r\n", "\n"], StringSplitOptions.None);
		if (lines.Length == 0)
			throw new IOException("Proxy controller response had no status line.");
		string[] statusParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (statusParts.Length < 2 || !int.TryParse(statusParts[1], out int statusCode))
			throw new IOException("Proxy controller returned an invalid status line.");

		Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
		for (int index = 1; index < lines.Length; index++)
		{
			int colon = lines[index].IndexOf(':');
			if (colon > 0)
				headers[lines[index][..colon].Trim()] = lines[index][(colon + 1)..].Trim();
		}

		int bodyStart = Math.Min(bytes.Length, headerEnd + 4);
		int bodyLength = Math.Max(0, bytes.Length - bodyStart);
		byte[] bodyBytes = new byte[bodyLength];
		Buffer.BlockCopy(bytes, bodyStart, bodyBytes, 0, bodyLength);
		if (headers.TryGetValue("Transfer-Encoding", out string? encoding)
			&& encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
			bodyBytes = DecodeChunked(bodyBytes);
		else if (headers.TryGetValue("Content-Length", out string? lengthText)
			&& int.TryParse(lengthText, out int contentLength)
			&& contentLength >= 0 && contentLength < bodyBytes.Length)
		{
			byte[] sliced = new byte[contentLength];
			Buffer.BlockCopy(bodyBytes, 0, sliced, 0, contentLength);
			bodyBytes = sliced;
		}
		return new(statusCode, Encoding.UTF8.GetString(bodyBytes));
	}

	private static int FindHeaderEnd(byte[] bytes)
	{
		for (int index = 0; index + 3 < bytes.Length; index++)
		{
			if (bytes[index] == '\r' && bytes[index + 1] == '\n'
				&& bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
				return index;
		}
		return -1;
	}

	private static byte[] DecodeChunked(byte[] body)
	{
		using MemoryStream output = new();
		int cursor = 0;
		while (cursor < body.Length)
		{
			int lineEnd = Array.IndexOf(body, (byte)'\n', cursor);
			if (lineEnd < 0)
				break;
			string sizeLine = Encoding.ASCII.GetString(body, cursor, lineEnd - cursor).Trim();
			int semicolon = sizeLine.IndexOf(';');
			if (semicolon >= 0)
				sizeLine = sizeLine[..semicolon].Trim();
			if (!int.TryParse(sizeLine, System.Globalization.NumberStyles.HexNumber,
				System.Globalization.CultureInfo.InvariantCulture, out int size) || size < 0)
				break;
			cursor = lineEnd + 1;
			if (size == 0)
				break;
			int available = Math.Min(size, body.Length - cursor);
			output.Write(body, cursor, available);
			cursor += size;
			if (cursor < body.Length && body[cursor] == '\r')
				cursor++;
			if (cursor < body.Length && body[cursor] == '\n')
				cursor++;
		}
		return output.ToArray();
	}

	private static async Task<string> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
	{
		await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
		using MemoryStream memory = new();
		byte[] buffer = new byte[8192];
		while (true)
		{
			int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
			if (read == 0)
				break;
			if (memory.Length + read > MaxResponseBytes)
				throw new InvalidDataException("Proxy controller response was too large.");
			memory.Write(buffer, 0, read);
		}
		return Encoding.UTF8.GetString(memory.ToArray());
	}
}
