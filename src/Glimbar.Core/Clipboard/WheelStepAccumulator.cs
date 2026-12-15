using System;

namespace Glimbar.Core.Clipboard;

public static class WheelStepAccumulator
{
	public const int WheelDeltaPerStep = 120;
	public const float MinScrollDelta = 14f;

	public static (int Steps, int Carry) Accumulate(int carry, int delta)
	{
		if (delta != 0 && Math.Sign(carry) != Math.Sign(delta)) carry = 0;
		long total = (long)carry + delta;
		return (-(int)(total / WheelDeltaPerStep), (int)(total % WheelDeltaPerStep));
	}

	public static int GetSwipeDirection(float distance) =>
		float.IsFinite(distance) && MathF.Abs(distance) >= MinScrollDelta ? -Math.Sign(distance) : 0;
}
