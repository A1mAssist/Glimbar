using System;
using System.Collections.Generic;
using System.Net.Http.Headers;

namespace Glimbar.Core.Clipboard;

public sealed record HttpHead
{
	public string Method { get; set; }
	public string Path { get; set; }
	public IReadOnlyDictionary<string, string> Query { get; set; }
	public IReadOnlyDictionary<string, string> Headers { get; set; }

	public HttpHead(string method, string path, IReadOnlyDictionary<string, string> query, IReadOnlyDictionary<string, string> headers)
	{
		Method = method;
		Path = path;
		Query = query;
		Headers = headers;
	}

	public long ContentLength =>
		Headers.TryGetValue("content-length", out string? value) && long.TryParse(value, out long length) ? length : 0L;

	public string ContentType => Headers.TryGetValue("content-type", out string? value) ? value : "";

	private static string? GetMultipartBoundary(string contentType)
	{
		if (!MediaTypeHeaderValue.TryParse(contentType, out var type) ||
			!string.Equals(type.MediaType, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
			return null;

		foreach (var parameter in type.Parameters)
		{
			if (!parameter.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase) || parameter.Value is not string boundary)
				continue;
			if (boundary.Length >= 2 && boundary[0] == '"' && boundary[^1] == '"')
				boundary = boundary[1..^1];
			return boundary.Length is > 0 and <= 70 ? boundary : null;
		}
		return null;
	}

	public string? ReadMultipartBoundary() => GetMultipartBoundary(ContentType);

	public void Deconstruct(
		out string method,
		out string path,
		out IReadOnlyDictionary<string, string> query,
		out IReadOnlyDictionary<string, string> headers)
	{
		method = Method;
		path = Path;
		query = Query;
		headers = Headers;
	}
}
