using System;

namespace Glimbar.Core.Media.Lyrics;

public static class ClampedDelta
{
	public static float Apply(float value, float delta, float max)
	{
		return Math.Clamp(value + delta, 0f, Math.Max(0f, max));
	}

	public static float ComputeDelta(float value, float delta, float extraDelta, float limit)
	{
		return Apply(Apply(value, delta, limit), extraDelta, limit) - value;
	}
}
