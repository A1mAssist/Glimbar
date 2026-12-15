using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct HoverDelays(double Normal, double Slim, double Overlay)
{
	public const int DefaultDelayMilliseconds = 150;
	public const int MinimumMilliseconds = 0;
	public const int MaximumMilliseconds = 1500;
	public const double MinimumSlimSeconds = 0.4;
	public const double MinimumOverlaySeconds = 0.6;
	public const double SettleDelaySeconds = 0.2;

	public double Hidden => Slim;

	public static HoverDelays FromMilliseconds(int milliseconds)
	{
		double seconds = Math.Clamp(milliseconds, MinimumMilliseconds, MaximumMilliseconds) / 1000.0;
		return new HoverDelays(seconds, Math.Max(seconds, MinimumSlimSeconds), Math.Max(seconds, MinimumOverlaySeconds));
	}

	public static bool HasSettled(double startedAt, double now, bool immediate) =>
		immediate || now - startedAt >= SettleDelaySeconds;
}
