namespace Glimbar.Core.Common;

public sealed class IntervalGate(long intervalMs, long initialTimestampMs = 0L)
{
	private readonly long _intervalMs = intervalMs;

	private long _lastTimestampMs = initialTimestampMs;

	public bool ShouldFire(long nowMs)
	{
		if (nowMs <= 0)
		{
			return false;
		}
		if (nowMs < _lastTimestampMs)
		{
			_lastTimestampMs = nowMs;
		}
		return nowMs - _lastTimestampMs >= _intervalMs;
	}

	public void Reset(long nowMs)
	{
		if (nowMs > 0)
		{
			_lastTimestampMs = nowMs;
		}
	}
}
