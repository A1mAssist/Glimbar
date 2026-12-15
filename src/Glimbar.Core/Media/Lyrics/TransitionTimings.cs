using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public static class TransitionTimings
{
	public const int MaxTabIndex = 20;

	public static readonly IReadOnlyList<TimeSpan> RefreshDelays = Array.AsReadOnly<TimeSpan>(new TimeSpan[3]
	{
		TimeSpan.FromSeconds(0.8),
		TimeSpan.FromSeconds(2.5),
		TimeSpan.FromSeconds(6L)
	});

	private static readonly TimeSpan _shortTransition = TimeSpan.FromMilliseconds(250L);

	private static readonly TimeSpan _longTransition = TimeSpan.FromMilliseconds(750L);

	public static TimeSpan? GetTransitionDuration(int tabIndex)
	{
		if (tabIndex <= 20)
		{
			return (tabIndex <= 1) ? _shortTransition : _longTransition;
		}
		return null;
	}

	public static int NormalizeTabIndex(int tabIndex)
	{
		if (tabIndex < 20)
		{
			return tabIndex;
		}
		return 0;
	}

	public static bool HasElapsedEnough(TimeSpan start, TimeSpan end)
	{
		return (end - start).Duration() >= LyricsDocumentParser.TimestampTolerance;
	}
}
