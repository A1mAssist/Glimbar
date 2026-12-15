using System;
using System.Globalization;
using System.Threading;

namespace Glimbar.Shell.Taskbar;

internal static class WallpaperFailureInjection
{
	private static readonly string[] _injectionParts = (Environment.GetEnvironmentVariable("GLIMBAR_TEST_WALLPAPER") ?? "").Split(':');

	private static readonly double _firstDelaySeconds = ReadDelaySeconds(1);

	private static readonly double _secondDelaySeconds = ReadDelaySeconds(2);

	private static int _failStepCount;

	private static int _stallStepCount;

	private static double ReadDelaySeconds(int index)
	{
		if (index >= _injectionParts.Length || !double.TryParse(_injectionParts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
		{
			return 0.0;
		}
		return Math.Max(0.0, result);
	}

	public static double? GetFailureDelay()
	{
		if (_injectionParts[0] == "fail")
		{
			return (Interlocked.Increment(ref _failStepCount) == 1) ? _firstDelaySeconds : _secondDelaySeconds;
		}
		return null;
	}

	public static double? GetStallDelay()
	{
		if (_injectionParts[0] != "stall")
		{
			return null;
		}
		int attempt = Interlocked.Increment(ref _stallStepCount);
		if (attempt == 1) return _firstDelaySeconds;
		return attempt - 1 <= _secondDelaySeconds ? 0.0 : null;
	}
}
