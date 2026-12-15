using System;

namespace Glimbar.Core.Media.Lyrics;

public static class EdgeFadeMask
{
	private const float _fadeWidth = 0.08f;

	public static float Evaluate(float position)
	{
		if (float.IsNaN(position) || position <= 0f || position >= 1f)
		{
			return 0f;
		}
		return SmoothStep(position / _fadeWidth) * SmoothStep((1f - position) / _fadeWidth);
	}

	private static float SmoothStep(float value)
	{
		value = Math.Clamp(value, 0f, 1f);
		return value * value * (3f - 2f * value);
	}
}
