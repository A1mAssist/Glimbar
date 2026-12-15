using System;
using System.Collections.Generic;
using System.Text;

namespace Glimbar.Core.Clipboard;

public static class HttpResponseWriter
{
	public const int MaxResponseBytes = 16384;
	public static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();

	private static byte[] BuildResponse(int statusCode, string contentType, ReadOnlySpan<byte> body, string extraHeaders)
	{
		string headers = $"HTTP/1.1 {statusCode} {GetReasonPhrase(statusCode)}\r\n" +
			$"Content-Type: {contentType}\r\n" +
			$"Content-Length: {body.Length}\r\n" +
			"Connection: close\r\n" +
			"Cache-Control: no-store\r\n" +
			$"{extraHeaders}\r\n";

		byte[] response = new byte[Encoding.ASCII.GetByteCount(headers) + body.Length];
		int headerLength = Encoding.ASCII.GetBytes(headers, response);
		body.CopyTo(response.AsSpan(headerLength));
		return response;
	}

	private static string GetReasonPhrase(int statusCode) => statusCode switch
	{
		200 => "OK",
		303 => "See Other",
		400 => "Bad Request",
		401 => "Unauthorized",
		403 => "Forbidden",
		404 => "Not Found",
		405 => "Method Not Allowed",
		409 => "Conflict",
		413 => "Payload Too Large",
		415 => "Unsupported Media Type",
		429 => "Too Many Requests",
		500 => "Internal Server Error",
		_ => "Unknown"
	};

	// Deck and phone sharing call these entry points for both sides of an exchange.
	public static HttpHead? ParseRequestHead(string requestHead) => HttpRequestParser.ParseHead(requestHead);

	public static IReadOnlyDictionary<string, string> ParseQueryString(string query) =>
		HttpRequestParser.ParseQuery(query);

	public static byte[] EncodeResponse(int statusCode, string contentType, ReadOnlySpan<byte> body, string extraHeaders = "") =>
		BuildResponse(statusCode, contentType, body, extraHeaders);

	public static string GetStatusReasonPhrase(int statusCode) => GetReasonPhrase(statusCode);
}
