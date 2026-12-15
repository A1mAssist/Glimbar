using System;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal record struct OpenTiming(long Asked, long Loop)
{
	public const long SlowOpenMilliseconds = 400L;

	private const long _maxMessageTimeSkewMs = 60000L;

	public static OpenTiming CaptureNow()
	{
		long tickCount = Environment.TickCount64;
		long messageAgeMs = (uint)(Environment.TickCount - Win32NativeApi.GetMessageTime());
		return new OpenTiming((messageAgeMs <= _maxMessageTimeSkewMs) ? (tickCount - messageAgeMs) : tickCount, tickCount);
	}

	public static string FormatDuration(long elapsedMs)
	{
		if (elapsedMs <= SlowOpenMilliseconds)
		{
			return "";
		}
		return "; " + ProcessResourceCounter.DescribeCurrentProcessResources();
	}
}
