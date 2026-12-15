using System;

namespace Glimbar.Core.UiSupport;

public static class FrameTimeAnalyzer
{
	private const int _bucketCount = 8;

	public static double ComputeRatio(int numeratorCount, int denominatorCount, double numerator, double denominator, bool useMax)
	{
		if (numeratorCount <= 0 || denominatorCount <= 0 || !(numerator > 0.0) || !(denominator > 0.0))
		{
			return 1.0;
		}
		double widthScale = numerator / (double)numeratorCount;
		double heightScale = denominator / (double)denominatorCount;
		if (!useMax)
		{
			return Math.Min(widthScale, heightScale);
		}
		return Math.Max(widthScale, heightScale);
	}

	public static int BucketFor(double ratio)
	{
		if (!(ratio > 0.0) || ratio >= 1.0)
		{
			return 8;
		}
		return Math.Clamp((int)Math.Ceiling(ratio * 8.0 - 1E-09), 1, 8);
	}
}
