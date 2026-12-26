using System;

namespace Glimbar.Core.Clipboard;

public static class VolumeBlurMapper
{
	public const int MinGlassBlur = 0;

	public const int MaxGlassBlur = 100;

	public const int NeutralGlassBlur = 50;

	private const float _blurBase = 4f;

	private const float _minOpacity = 0.7f;

	public static int ClampGlassBlur(int blurPercent)
	{
		return Math.Clamp(blurPercent, 0, 100);
	}

	public static float GetBlurMultiplier(int blurPercent)
	{
		return MathF.Pow(4f, (float)(ClampGlassBlur(blurPercent) - 50) / 50f);
	}

	// Windows controls native blur. Continue the existing 28% → 40% tint ramp above the midpoint.
	public static float GetNativeTintOpacity(int blurPercent) =>
		0.40f + 0.12f * (ClampGlassBlur(blurPercent) - NeutralGlassBlur) / NeutralGlassBlur;

	public static GlassBlurLook ComputeGlassBlurLook(int blurPercent, float baseSigma, float baseScale = 1f)
	{
		int clampedBlur = ClampGlassBlur(blurPercent);
		if (clampedBlur == 50)
		{
			return new GlassBlurLook(baseSigma, baseScale, 1f);
		}
		float sigma = baseSigma * GetBlurMultiplier(clampedBlur);
		float scale = ((sigma > baseSigma) ? (baseScale * baseSigma / sigma) : baseScale);
		float tint = ((clampedBlur >= 50) ? 1f : (0.7f + 0.3f * (float)clampedBlur / 50f));
		return new GlassBlurLook(sigma, scale, tint);
	}
}
