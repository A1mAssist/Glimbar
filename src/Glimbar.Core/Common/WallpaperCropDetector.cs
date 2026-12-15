using System;

namespace Glimbar.Core.Common;

public static class WallpaperCropDetector
{
	private const int _minimumSide = 24;

	private const byte _opaqueAlpha = 8;

	private const byte _transparentAlpha = 16;

	private const byte _borderAlpha = 128;

	private const double _opaqueCoverage = 0.9;

	public static bool HasTransparentBorder(ReadOnlySpan<byte> bgra, int width, int height)
	{
		if (HasEnoughPixels(bgra, width, height))
		{
			int inset = MeasureBorderDepth(bgra, width, height);
			if (inset > 0)
			{
				return FindOpaqueBounds(bgra, width, height, inset, _borderAlpha).Right >= 0;
			}
		}
		return false;
	}

	public static (int Left, int Top, int Side) DetectCrop(ReadOnlySpan<byte> bgra, int width, int height)
	{
		(int, int, int) fallback = (0, 0, Math.Min(width, height));
		if (HasEnoughPixels(bgra, width, height))
		{
			int inset = MeasureBorderDepth(bgra, width, height);
			if (inset > 0)
			{
				var (left, top, right, bottom) = FindOpaqueBounds(bgra, width, height, inset, 17);
				if (right < 0)
				{
					return fallback;
				}
				int side = Math.Max(right - left + 1, bottom - top + 1);
				int cropLeft = Math.Clamp((left + right + 1 - side) / 2, 0, Math.Max(0, width - side));
				int cropTop = Math.Clamp((top + bottom + 1 - side) / 2, 0, Math.Max(0, height - side));
				return (Left: cropLeft, Top: cropTop, Side: Math.Min(side, Math.Min(width, height)));
			}
		}
		return fallback;
	}

	private static bool HasEnoughPixels(ReadOnlySpan<byte> bgra, int width, int height)
	{
		if (width >= _minimumSide && height >= _minimumSide)
		{
			return bgra.Length >= width * height * 4;
		}
		return false;
	}

	private static int MeasureBorderDepth(ReadOnlySpan<byte> bgra, int width, int height)
	{
		int maxDepth = Math.Max(3, Math.Min(width, height) / 12);
		int[] opaqueCounts = new int[maxDepth + 1];
		int[] transparentCounts = new int[maxDepth + 1];
		int[] sampleCounts = new int[maxDepth + 1];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				int depth = Math.Min(Math.Min(x, y), Math.Min(width - 1 - x, height - 1 - y));
				if (depth <= maxDepth)
				{
					byte alpha = bgra[(y * width + x) * 4 + 3];
					sampleCounts[depth]++;
					if (alpha > _opaqueAlpha)
					{
						opaqueCounts[depth]++;
					}
					if (alpha <= _transparentAlpha)
					{
						transparentCounts[depth]++;
					}
				}
			}
		}
		if ((double)opaqueCounts[0] < (double)sampleCounts[0] * _opaqueCoverage)
		{
			return -1;
		}
		for (int depthIndex = 1; depthIndex <= maxDepth; depthIndex++)
		{
			if ((double)transparentCounts[depthIndex] >= (double)sampleCounts[depthIndex] * _opaqueCoverage)
			{
				return depthIndex;
			}
			if ((double)opaqueCounts[depthIndex] < (double)sampleCounts[depthIndex] * _opaqueCoverage)
			{
				return -1;
			}
		}
		return -1;
	}

	private static (int Left, int Top, int Right, int Bottom) FindOpaqueBounds(ReadOnlySpan<byte> bgra, int width, int height, int inset, int alphaThreshold)
	{
		int left = width;
		int top = height;
		int right = -1;
		int bottom = -1;
		for (int y = inset + 1; y < height - inset - 1; y++)
		{
			for (int x = inset + 1; x < width - inset - 1; x++)
			{
				if (bgra[(y * width + x) * 4 + 3] >= alphaThreshold)
				{
					left = Math.Min(left, x);
					top = Math.Min(top, y);
					right = Math.Max(right, x);
					bottom = Math.Max(bottom, y);
				}
			}
		}
		return (Left: left, Top: top, Right: right, Bottom: bottom);
	}
}
