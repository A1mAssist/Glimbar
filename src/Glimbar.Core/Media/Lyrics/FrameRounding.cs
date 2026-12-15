using System;

namespace Glimbar.Core.Media.Lyrics;

public static class FrameRounding
{
	private const float _roundingBias = 1f / 32f;

	public static float RoundToPixel(float value)
	{
		return MathF.Floor(value + 0.5f + 1f / 32f);
	}
}
