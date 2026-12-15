using System;
using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

internal static class HttpRequestParser
{
	internal static HttpHead? ParseHead(string requestHead)
	{
		string[] lines = requestHead.Split("\r\n");
		string[] requestLine = lines[0].Split(' ');
		if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
			return null;

		string method = requestLine[0].ToUpperInvariant();
		string target = requestLine[1];
		if (method is not ("GET" or "POST" or "HEAD") || !target.StartsWith('/'))
			return null;

		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in lines.AsSpan(1))
		{
			int colon = line.IndexOf(':');
			if (colon <= 0)
				continue;

			string name = line[..colon].Trim().ToLowerInvariant();
			headers[name] = line[(colon + 1)..].Trim();
		}

		int queryStart = target.IndexOf('?');
		string path = queryStart < 0 ? target : target[..queryStart];
		string query = queryStart < 0 ? "" : target[(queryStart + 1)..];
		return new HttpHead(method, Uri.UnescapeDataString(path), ParseQuery(query), headers);
	}

	internal static IReadOnlyDictionary<string, string> ParseQuery(string query)
	{
		var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int separator = pair.IndexOf('=');
			string name = DecodeQueryComponent(separator < 0 ? pair : pair[..separator]);
			if (name.Length > 0)
				parameters[name] = separator < 0 ? "" : DecodeQueryComponent(pair[(separator + 1)..]);
		}
		return parameters;
	}

	private static string DecodeQueryComponent(string value)
	{
		try
		{
			return Uri.UnescapeDataString(value.Replace('+', ' '));
		}
		catch (UriFormatException)
		{
			return "";
		}
	}
}
