using System;

namespace Glimbar.Core.UiSupport;

public static class LockKeyDetector
{
	private const int _alphaThreshold = 128;

	private const int _maxChannelDelta = 24;

	private const int _darkLevel = 70;

	private const int _brightLevel = 185;

	private const double _maxOpaqueRatio = 0.8;

	private const double _uniformRatio = 0.97;

	public static bool IsLockKeyOverlay(ReadOnlySpan<byte> pixels)
	{
		int pixelCount = pixels.Length / 4;
		if (pixelCount == 0)
		{
			return false;
		}
		int opaqueCount = 0;
		int darkCount = 0;
		int brightCount = 0;
		for (int index = 0; index + 3 < pixels.Length; index += 4)
		{
			if (pixels[index + 3] < 128)
			{
				continue;
			}
			opaqueCount++;
			int minChannel = Math.Min(pixels[index], Math.Min(pixels[index + 1], pixels[index + 2]));
			int maxChannel = Math.Max(pixels[index], Math.Max(pixels[index + 1], pixels[index + 2]));
			if (maxChannel - minChannel <= 24)
			{
				if (maxChannel < 70)
				{
					darkCount++;
				}
				else if (minChannel > 185)
				{
					brightCount++;
				}
			}
		}
		if (opaqueCount > 0 && (double)opaqueCount <= (double)pixelCount * 0.8)
		{
			return (double)Math.Max(darkCount, brightCount) >= (double)opaqueCount * 0.97;
		}
		return false;
	}
}
