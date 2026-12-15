using System;

namespace Glimbar.Core.Common;

public static class BarThicknessScale
{
	public const float MaxThickness = 11f;

	public const float MinThickness = 1.5f;

	public static float GetBarThickness(int scalePercent)
	{
		if (scalePercent > 0)
		{
			return MathF.Max(1.5f, 11f * (float)Math.Clamp(scalePercent, 0, 100) / 100f);
		}
		return 0f;
	}
}
