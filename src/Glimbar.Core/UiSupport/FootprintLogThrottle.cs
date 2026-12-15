namespace Glimbar.Core.UiSupport;

public sealed class FootprintLogThrottle
{
	public const double SpikeThresholdMegabytes = 180.0;

	public const double LogIntervalSeconds = 30.0;

	private const double _minDelta = 50.0;

	private const double _windowMs = 600.0;

	private double _nextAllowedAt;

	private double _lastLogAt = double.NegativeInfinity;

	private double _lastValue;

	public bool ShouldLog(double now)
	{
		if (now < _nextAllowedAt)
		{
			return false;
		}
		_nextAllowedAt = now + 30.0;
		return true;
	}

	public bool ShouldLogSpike(double now, double value)
	{
		if (value <= 180.0)
		{
			_lastValue = 0.0;
			return false;
		}
		if (!(now - _lastLogAt >= 600.0) && (!(_lastValue > 0.0) || !(value >= _lastValue + 50.0)))
		{
			return false;
		}
		_lastLogAt = now;
		_lastValue = value;
		return true;
	}
}
