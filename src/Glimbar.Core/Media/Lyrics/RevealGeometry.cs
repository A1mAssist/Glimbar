using System;

namespace Glimbar.Core.Media.Lyrics;

public static class RevealGeometry
{
	public const int PercentScale = 100;

	public static float NormalizePercent(int percent)
	{
		return (float)Math.Clamp(percent, 0, 100) / 100f;
	}

	public static float ComputeReveal(float width, float progress, float extent, bool clampToExtent, float reveal)
	{
		float revealFraction = Math.Clamp(reveal, 0f, 1f);
		float startWidth = width / 2f * revealFraction;
		float endWidth = extent * revealFraction;
		if (clampToExtent)
		{
			startWidth = MathF.Min(startWidth, endWidth);
		}
		return startWidth + (endWidth - startWidth) * Math.Clamp(progress, 0f, 1f);
	}

	public static float ClampStart(float start, float end, float minVisible)
	{
		return MathF.Max(start, end - minVisible);
	}
}
