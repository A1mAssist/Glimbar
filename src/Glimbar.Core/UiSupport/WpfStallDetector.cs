namespace Glimbar.Core.UiSupport;

public sealed class WpfStallDetector
{
	public const int ConsecutiveStallThreshold = 3;

	private int _probeSampleCount;

	private bool _hasSeenCpuTemperature;

	private bool _hasSeenGpuTemperature;

	public bool ShouldReserveCpuTemperatureWidth()
	{
		if (!_hasSeenCpuTemperature)
		{
			return _probeSampleCount < 3;
		}
		return true;
	}

	public bool ShouldReserveGpuTemperatureWidth()
	{
		if (!_hasSeenGpuTemperature)
		{
			return _probeSampleCount < 3;
		}
		return true;
	}

	public void Record(bool hasCpuTemperature, bool hasGpuTemperature)
	{
		_hasSeenCpuTemperature |= hasCpuTemperature;
		_hasSeenGpuTemperature |= hasGpuTemperature;
		if (_probeSampleCount < 3)
		{
			_probeSampleCount++;
		}
	}
}
