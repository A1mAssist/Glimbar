using System;

namespace Glimbar.Core.Media.Lyrics;

public sealed class TimestampStabilizer(long tolerance)
{
	private readonly long _tolerance = tolerance;
	private long? _expectedTimestamp;

	public long Stabilize(long timestamp, int step)
	{
		if (_expectedTimestamp is long expected && Math.Abs(timestamp - expected) < _tolerance)
			timestamp = expected;
		_expectedTimestamp = timestamp + step;
		return timestamp;
	}
}
