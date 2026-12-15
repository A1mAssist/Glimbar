using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class BrowserUrlMatcher
{
	public static bool IsKnownUrl(string candidateUrl, IEnumerable<string> knownUrls, IEnumerable<string> sameHostUrls)
	{
		if (ParseUrl(candidateUrl) is not { } candidate) return false;
		return sameHostUrls.Any(url => ParseUrl(url)?.Host == candidate.Host) ||
			knownUrls.Any(url => ParseUrl(url) == candidate);
	}

	public static string? FindBuiltInKey(string url, IEnumerable<(string Key, string Url)> builtIn)
	{
		if (ParseUrl(url) is not { } candidate) return null;
		foreach (var site in builtIn)
			if (ParseUrl(site.Url)?.Host == candidate.Host) return site.Key;
		return null;
	}

	private static (string Host, int? Port, string Path, string Query)? ParseUrl(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
			return null;

		string host = uri.Host.ToLowerInvariant();
		if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
		return (host, uri.IsDefaultPort ? null : uri.Port, uri.AbsolutePath.TrimEnd('/'), uri.Query);
	}
}
