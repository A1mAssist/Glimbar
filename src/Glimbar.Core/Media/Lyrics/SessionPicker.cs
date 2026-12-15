using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public static class SessionPicker
{
	public static int Select(IReadOnlyList<SessionFacts> sessions, string preferredAppId, string fallbackAppId, string pinnedSessionId = "")
	{
		if (sessions.Count == 0)
		{
			return -1;
		}
		int playingIndex = FindIndex(sessions, preferredAppId, (SessionFacts facts) => facts.State == PlaybackState.Playing);
		if (playingIndex >= 0)
		{
			return playingIndex;
		}
		if (pinnedSessionId.Length > 0)
		{
			for (int pinnedIndex = 0; pinnedIndex < sessions.Count; pinnedIndex++)
			{
				if (sessions[pinnedIndex].Id == pinnedSessionId && !sessions[pinnedIndex].IsFinished)
				{
					return pinnedIndex;
				}
			}
		}
		for (int fallbackIndex = 0; fallbackIndex < sessions.Count; fallbackIndex++)
		{
			if (sessions[fallbackIndex].Id == fallbackAppId && !sessions[fallbackIndex].IsFinished)
			{
				return fallbackIndex;
			}
		}
		int bestIndex = -1;
		for (int index = 0; index < sessions.Count; index++)
		{
			if (!sessions[index].IsFinished && (bestIndex < 0 || sessions[index].Weight > sessions[bestIndex].Weight))
			{
				bestIndex = index;
			}
		}
		if (bestIndex >= 0)
		{
			return bestIndex;
		}
		int preferredIndex = FindIndex(sessions, preferredAppId, _ => true);
		if (preferredIndex < 0)
		{
			return 0;
		}
		return preferredIndex;
	}

	private static int FindIndex(IReadOnlyList<SessionFacts> sessions, string appId, Func<SessionFacts, bool> predicate)
	{
		int firstMatch = -1;
		for (int index = 0; index < sessions.Count; index++)
		{
			if (predicate(sessions[index]))
			{
				if (sessions[index].Id == appId)
				{
					return index;
				}
				if (firstMatch < 0)
				{
					firstMatch = index;
				}
			}
		}
		return firstMatch;
	}
}
