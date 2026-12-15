using System;

namespace Glimbar.Core.UiSupport;

public static class GpuAdapterLoadTracker
{
	public const int WheelDeltaUnit = 120;

	public const double PixelsPerScrollLine = 16.0;

	public static double ComputeAdapterLoad(int deltaFrames, int sampleCount, double fallbackPercent)
	{
		double pixelsPerNotch = ((sampleCount < 0) ? Math.Max(fallbackPercent, 0.0) : ((double)sampleCount * 16.0));
		return (0.0 - (double)deltaFrames) / 120.0 * pixelsPerNotch;
	}
}
