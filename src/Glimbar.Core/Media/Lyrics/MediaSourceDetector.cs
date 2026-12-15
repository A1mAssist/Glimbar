using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Media.Lyrics;

public static class MediaSourceDetector
{
	private static readonly string[] _browserNeedles = new string[11]
	{
		"chrome",
		"msedge",
		"firefox",
		"308046B0AF4A39CB",
		"brave",
		"opera",
		"vivaldi",
		"TheBrowserCompany",
		"zen.exe",
		"yandex",
		"msedgewebview2"
	};

	private static readonly string[] _musicHosts = new string[14]
	{
		"music.youtube.com",
		"spotify.com",
		"soundcloud.com",
		"music.apple.com",
		"deezer.com",
		"tidal.com",
		"bandcamp.com",
		"pandora.com",
		"audiomack.com",
		"anghami.com",
		"jiosaavn.com",
		"gaana.com",
		"boomplay.com",
		"qobuz.com"
	};

	private static readonly string[] _musicSourceSuffixes = new string[3]
	{
		"on SoundCloud",
		"| Bandcamp",
		"| Audiomack"
	};

	public static bool ShouldTrustPage(string appId, string windowTitle, string? pageHost, IReadOnlyList<string> pageTokens)
	{
		if (pageHost != null && pageHost.Length > 0)
		{
			return IsMusicHost(pageHost);
		}
		if (!IsBrowserProcess(appId))
		{
			return true;
		}
		if (windowTitle.Trim().Length > 0)
		{
			return true;
		}
		return pageTokens.Any((string text) => _musicSourceSuffixes.Any((string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase)));
	}

	public static LyricTimings GetTimingMode(bool hasTimeline, bool allowFallback)
	{
		if (allowFallback)
		{
			if (!hasTimeline)
			{
				return LyricTimings.SameTrackOnly;
			}
			return LyricTimings.Any;
		}
		return LyricTimings.None;
	}

	public static bool IsBrowserProcess(string processName)
	{
		return _browserNeedles.Any((string value) => processName.Contains(value, StringComparison.OrdinalIgnoreCase));
	}

	private static bool IsMusicHost(string host)
	{
		host = host.Trim().ToLowerInvariant();
		if (host.StartsWith("music.amazon.", StringComparison.Ordinal))
		{
			return true;
		}
		return _musicHosts.Any((string text) => host == text || host.EndsWith("." + text, StringComparison.Ordinal));
	}
}
