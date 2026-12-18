using System;

namespace Glimbar.Core.Common;

public static class FrameScheduling
{
	public const uint DormantTaskbarPollDelayMs = 100u;
	public const uint DormantFocusTimerDelayMs = 250u;
	public const uint DormantIdleDelayMs = 1000u;

	public static uint AnimationDelay(bool drewFrame, bool skippedFrame) =>
		drewFrame ? 0u : skippedFrame ? 4u : 2u;

	public static uint IdleDelay(bool pointerNearby, double hudRemaining)
	{
		uint delay = pointerNearby ? 50u : 100u;
		return hudRemaining > 0 ? LimitDelay(delay, hudRemaining) : delay;
	}

	public static uint VisibleIdleDelay(
		bool pointerNearby,
		double hudRemaining,
		double? periodicRemaining,
		bool hiddenTaskbarPoll,
		uint idleFaceDelay,
		uint idleFaceMediaDelay,
		uint snowDelay,
		bool flyoutAdjusting)
	{
		uint delay = IdleDelay(pointerNearby, hudRemaining);
		if (periodicRemaining is double periodic)
			delay = LimitDelay(delay, periodic);
		if (hiddenTaskbarPoll)
			delay = Math.Min(delay, DormantTaskbarPollDelayMs);
		delay = Math.Min(delay, idleFaceDelay);
		delay = Math.Min(delay, idleFaceMediaDelay);
		delay = Math.Min(delay, snowDelay);
		return flyoutAdjusting ? Math.Min(delay, 30u) : delay;
	}

	public static uint DormantDelay(bool hiddenTaskbarPoll, bool focusRunning, double hudRemaining)
	{
		if (hiddenTaskbarPoll)
			return DormantTaskbarPollDelayMs;
		if (focusRunning)
			return DormantFocusTimerDelayMs;
		return hudRemaining > 0 ? LimitDelay(DormantIdleDelayMs, hudRemaining) : DormantIdleDelayMs;
	}

	public static uint LimitDelay(uint delay, double seconds) =>
		(uint)Math.Clamp(seconds * 1000, 1, delay);
}
