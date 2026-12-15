using System;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Widgets.Data;

public static class MeetingLinkDetector
{
	private static readonly (string Host, string? Path, string Service)[] _meetingHosts =
	{
		("zoom.us", "/j/", "Zoom"),
		("zoom.us", "/my/", "Zoom"),
		("zoom.us", "/s/", "Zoom"),
		("zoomgov.com", "/j/", "Zoom"),
		("teams.microsoft.com", "/l/meetup-join", "Teams"),
		("teams.microsoft.com", "/meet/", "Teams"),
		("teams.live.com", "/meet/", "Teams"),
		("meet.google.com", null, "Google Meet"),
		("webex.com", null, "Webex"),
		("meet.goto.com", null, "GoTo"),
		("gotomeeting.com", "/join/", "GoTo"),
		("whereby.com", null, "Whereby"),
		("meet.jit.si", null, "Jitsi"),
		("chime.aws", null, "Chime"),
		("bluejeans.com", null, "BlueJeans"),
		("around.co", null, "Around")
	};

	public static string FindMeetingLink(params string?[] texts)
	{
		foreach (string? text in texts)
		{
			if (string.IsNullOrEmpty(text))
			{
				continue;
			}
			foreach (Match match in HttpUrlRegex.GetRegex().Matches(text))
			{
				string link = match.Value.TrimEnd('.', ',', ';', '>');
				if (GetServiceName(link) is not null)
				{
					return link;
				}
			}
		}
		return "";
	}

	public static string? GetServiceName(string uri)
	{
		if (!Uri.TryCreate(uri, UriKind.Absolute, out Uri? result) || result.Scheme != Uri.UriSchemeHttps)
		{
			return null;
		}
		foreach (var (host, path, service) in _meetingHosts)
		{
			if ((result.Host.Equals(host, StringComparison.OrdinalIgnoreCase) || result.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase))
				&& (path == null ? result.AbsolutePath.Length > 1 : result.AbsolutePath.StartsWith(path, StringComparison.OrdinalIgnoreCase)))
			{
				return service;
			}
		}
		return null;
	}
}
