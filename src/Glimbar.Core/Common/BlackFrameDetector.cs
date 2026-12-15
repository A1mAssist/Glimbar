using System;

namespace Glimbar.Core.Common;

public static class BlackFrameDetector
{
	public enum Reason
	{
		None,
		Black,
		Holed
	}

	public const float BlackLumaThreshold = 0.004f;

	public const float HoleRatioThreshold = 0.1f;

	public const int SampleColumns = 24;

	public const int SampleRows = 12;

	public static Reason ClassifyFrame(float meanLuma, float holeRatio, bool probeEnabled, Func<bool> hasHole)
	{
		if (meanLuma < BlackLumaThreshold)
		{
			return Reason.Black;
		}
		if (probeEnabled && holeRatio >= HoleRatioThreshold && hasHole())
		{
			return Reason.Holed;
		}
		return Reason.None;
	}

	public static float MeasureBlackPixelRatio(ReadOnlySpan<byte> bgra, int stride, int width, int height)
	{
		int blackPixels = 0;
		int sampledPixels = 0;
		int columnStep = Math.Max(1, width / SampleColumns);
		int rowStep = Math.Max(1, height / SampleRows);
		for (int y = 0; y < height; y += rowStep)
		{
			long rowOffset = (long)y * (long)stride;
			for (int x = 0; x < width; x += columnStep)
			{
				int pixelOffset = (int)(rowOffset + x * 4);
				if (pixelOffset + 2 < bgra.Length)
				{
					if (bgra[pixelOffset] <= 1 && bgra[pixelOffset + 1] <= 1 && bgra[pixelOffset + 2] <= 1)
					{
						blackPixels++;
					}
					sampledPixels++;
				}
			}
		}
		if (sampledPixels != 0)
		{
			return (float)blackPixels / (float)sampledPixels;
		}
		return 0f;
	}
}
