using System;

namespace Glimbar.Core.Media;

public sealed class VolumeGlyphTransition
{
	public const float HighThreshold = 0.34f;
	public const float SilenceThreshold = 0.001f;
	private const float EaseRate = 18f;
	private const float SettleEpsilon = 0.004f;
	private float _targetSilent;
	private float _targetHigh;

	public float SilentAmount { get; private set; }
	public float HighAmount { get; private set; }
	public float SilentWeight => SilentAmount;
	public float LowWeight => MathF.Max(0f, (1f - SilentAmount) * (1f - HighAmount));
	public float HighWeight => MathF.Max(0f, (1f - SilentAmount) * HighAmount);
	public bool IsAnimating =>
		MathF.Abs(SilentAmount - _targetSilent) > SettleEpsilon ||
		MathF.Abs(HighAmount - _targetHigh) > SettleEpsilon;

	public static bool IsSilent(float level, bool muted) => muted || level <= SilenceThreshold;
	public static bool IsHigh(float level, bool muted) => !muted && level > HighThreshold;

	public void Advance(float deltaSeconds, float level, bool muted, bool snap)
	{
		_targetSilent = IsSilent(level, muted) ? 1f : 0f;
		_targetHigh = IsHigh(level, muted) ? 1f : 0f;
		if (snap)
		{
			SilentAmount = _targetSilent;
			HighAmount = _targetHigh;
			return;
		}
		if (deltaSeconds <= 0f)
		{
			return;
		}
		float amount = 1f - MathF.Exp(-MathF.Min(deltaSeconds, 0.1f) * EaseRate);
		SilentAmount = Step(SilentAmount, _targetSilent, amount);
		HighAmount = Step(HighAmount, _targetHigh, amount);
	}

	private static float Step(float current, float target, float amount)
	{
		if (MathF.Abs(current - target) <= SettleEpsilon)
		{
			return target;
		}
		return current + (target - current) * amount;
	}
}
