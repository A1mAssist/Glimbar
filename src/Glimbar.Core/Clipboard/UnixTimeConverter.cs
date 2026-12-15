using System;

namespace Glimbar.Core.Clipboard;

public static class UnixTimeConverter
{
	private static readonly long _minUnixMilliseconds = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();

	private static readonly long _maxUnixMilliseconds = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

	public static DateTimeOffset FromUnixMillisecondsOrFallback(long milliseconds, DateTimeOffset fallback)
	{
		if (milliseconds >= _minUnixMilliseconds && milliseconds <= _maxUnixMilliseconds)
		{
			return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
		}
		return fallback;
	}
}
