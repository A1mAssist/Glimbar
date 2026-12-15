using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.UiSupport;

public static class YouTubeUrlParser
{
	public const int MaximumDimension = 400;

	private static readonly string[] _youtubeHostMarkers = new string[5]
	{
		"Chrome",
		"MSEdge",
		"Brave",
		"Vivaldi",
		"Opera"
	};

	public static bool ContainsYouTubeHost(string? text)
	{
		if (text != null && text.Length > 0)
		{
			return _youtubeHostMarkers.Any((string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase));
		}
		return false;
	}

	public static bool IsWithinLimit(int width, int height)
	{
		return Math.Max(width, height) < 400;
	}

	public static bool ContainsIgnoreCase(string? text, string? value)
	{
		if (value != null && value.Length > 2 && text != null && text.Length > 0)
		{
			return text.Contains(value.Trim(), StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	public static string? ExtractVideoId(string? url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return null;
		}
		string normalizedUrl = url.Trim();
		if (!normalizedUrl.Contains("://", StringComparison.Ordinal))
		{
			normalizedUrl = "https://" + normalizedUrl;
		}
		if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out Uri? uri))
		{
			return null;
		}
		string host = uri.Host.ToLowerInvariant();
		string? videoId = null;
		if (host == "youtu.be")
		{
			videoId = uri.AbsolutePath.Trim('/');
		}
		else if (host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal))
		{
			string absolutePath = uri.AbsolutePath;
			if (absolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
			{
				videoId = ReadQueryParameter(uri.Query, "v");
			}
			else if (absolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase) || absolutePath.StartsWith("/live/", StringComparison.OrdinalIgnoreCase))
			{
				videoId = absolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
			}
		}
		if (videoId == null || !YouTubeVideoIdRegex.GetRegex().IsMatch(videoId))
		{
			return null;
		}
		return videoId;
	}

	public static IReadOnlyList<string> BuildWatchUrls(string videoId)
	{
		return Array.AsReadOnly<string>(new string[3]
		{
			"https://i.ytimg.com/vi/" + videoId + "/maxresdefault.jpg",
			"https://i.ytimg.com/vi/" + videoId + "/sddefault.jpg",
			"https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg"
		});
	}

	private static string? ReadQueryParameter(string query, string name)
	{
		string[] parameters = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
		foreach (string parameter in parameters)
		{
			int separator = parameter.IndexOf('=', StringComparison.Ordinal);
			if (separator > 0 && parameter.Substring(0, separator) == name)
			{
				return Uri.UnescapeDataString(parameter.Substring(separator + 1));
			}
		}
		return null;
	}
}
