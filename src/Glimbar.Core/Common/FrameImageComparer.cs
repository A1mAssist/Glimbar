using System;

namespace Glimbar.Core.Common;

public static class FrameImageComparer
{
	private const double _maxMeanChannelDelta = 6.0;

	public static bool AreFramesSimilar(byte[] previous, byte[] current, int width, int height)
	{
		int byteCount = width * height * 4;
		if (width <= 0 || height <= 0 || previous.Length != byteCount || current.Length != byteCount)
		{
			return false;
		}
		long totalDelta = 0L;
		for (int index = 0; index < byteCount; index++)
		{
			totalDelta += Math.Abs(previous[index] - current[index]);
		}
		return (double)totalDelta / (double)byteCount <= _maxMeanChannelDelta;
	}
}
