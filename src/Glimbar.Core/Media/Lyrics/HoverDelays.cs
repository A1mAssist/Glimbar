using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct HoverDelays(double Normal, double Slim, double Overlay)
{
	public const int DefaultDelayMilliseconds = 150;
	public const int MinimumMilliseconds = 0;
	public const int MaximumMilliseconds = 1500;
	public const double SettleDelaySeconds = 0.2;

	public double Hidden => Slim;

	public static HoverDelays FromMilliseconds(int milliseconds)
		=> FromMilliseconds(milliseconds, milliseconds, milliseconds);

	public static HoverDelays FromMilliseconds(int normalMilliseconds, int slimMilliseconds, int overlayMilliseconds)
	{
		return new HoverDelays(
			ToSeconds(normalMilliseconds),
			ToSeconds(slimMilliseconds),
			ToSeconds(overlayMilliseconds));
	}

	private static double ToSeconds(int milliseconds) =>
		Math.Clamp(milliseconds, MinimumMilliseconds, MaximumMilliseconds) / 1000.0;

	public static bool HasSettled(double startedAt, double now, bool immediate, bool reduceMotion = false) =>
		immediate || reduceMotion || now - startedAt >= SettleDelaySeconds;
}
