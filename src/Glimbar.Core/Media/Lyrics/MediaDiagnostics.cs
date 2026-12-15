using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Media.Lyrics;

public static class MediaDiagnostics
{
	public static string Describe(IReadOnlyList<SessionSeen> allowedSessions, IReadOnlyList<SessionSeen> hiddenSessions, string? shown)
	{
		if (allowedSessions.Count == 0 && hiddenSessions.Count == 0)
		{
			return "Media: Windows lists no player";
		}
		string text = ((allowedSessions.Count > 0) ? ("Media: Windows lists " + JoinSessions(allowedSessions)) : "Media: Windows lists no player the card may show");
		if (hiddenSessions.Count > 0)
		{
			text = text + "; left out by the card's choice of apps: " + JoinSessions(hiddenSessions);
		}
		return text + "; the card shows " + ((shown == null) ? "nothing" : DescribeShown(shown));
	}

	private static string JoinSessions(IReadOnlyList<SessionSeen> sessions)
	{
		return string.Join(", ", sessions.Select((SessionSeen session) => DescribeShown(session.Id) + " (" + session.State.ToString().ToLowerInvariant() + ")"));
	}

	private static string DescribeShown(string shown)
	{
		if (shown.Length <= 0)
		{
			return "(no app id)";
		}
		return shown;
	}
}
