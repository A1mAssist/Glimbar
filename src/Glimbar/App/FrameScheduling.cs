using System;
using System.Threading;

namespace Glimbar.App;

// Requests may come from service callbacks on other threads. The render loop
// consumes them before drawing so updates during a draw survive for the next pass.
internal sealed class RedrawRequest
{
	private int _pending = 1;

	public void Request() => Volatile.Write(ref _pending, 1);
	public bool Consume() => Interlocked.Exchange(ref _pending, 0) != 0;
}

internal static class FrameScheduling
{
	public static uint AnimationDelay(bool drewFrame, bool skippedFrame) =>
		drewFrame ? 0u : skippedFrame ? 4u : 2u;

	public static uint IdleDelay(bool pointerNearby, double hudRemaining)
	{
		uint delay = pointerNearby ? 50u : 100u;
		if (hudRemaining > 0)
			delay = LimitDelay(delay, hudRemaining);
		return delay;
	}

	public static uint LimitDelay(uint delay, double seconds) =>
		(uint)Math.Clamp(seconds * 1000, 1, delay);
}
