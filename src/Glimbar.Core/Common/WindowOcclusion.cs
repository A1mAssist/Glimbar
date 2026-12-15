using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Common;

public static class WindowOcclusion
{
	private const int _sampleColumns = 48;

	private const int _sampleRows = 27;

	public const double MinVisibleFraction = 0.02;

	public static double ComputeOccludedFraction(ScreenRect bounds, IReadOnlyList<ScreenRect> obstacles)
	{
		if (bounds.IsEmpty)
		{
			return 1.0;
		}
		ScreenRect[] overlapping = obstacles.Where((ScreenRect obstacle) => obstacle.Left < bounds.Right && obstacle.Right > bounds.Left && obstacle.Top < bounds.Bottom && obstacle.Bottom > bounds.Top).ToArray();
		if (overlapping.Length == 0)
		{
			return 0.0;
		}
		int coveredSamples = 0;
		for (int row = 0; row < _sampleRows; row++)
		{
			double sampleY = (double)bounds.Top + ((double)row + 0.5) * (double)bounds.Height / _sampleRows;
			for (int column = 0; column < _sampleColumns; column++)
			{
				double sampleX = (double)bounds.Left + ((double)column + 0.5) * (double)bounds.Width / _sampleColumns;
				foreach (ScreenRect obstacle in overlapping)
				{
					if (!(sampleX < (double)obstacle.Left) && !(sampleX >= (double)obstacle.Right) && !(sampleY < (double)obstacle.Top) && !(sampleY >= (double)obstacle.Bottom))
					{
						coveredSamples++;
						break;
					}
				}
			}
		}
		return (double)coveredSamples / (_sampleColumns * _sampleRows);
	}

	public static bool HasVisibleArea(ScreenRect bounds, IReadOnlyList<ScreenRect> obstacles)
	{
		if (!bounds.IsEmpty)
		{
			return 1.0 - ComputeOccludedFraction(bounds, obstacles) >= MinVisibleFraction;
		}
		return false;
	}
}
