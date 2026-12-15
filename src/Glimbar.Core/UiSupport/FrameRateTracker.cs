using System;

namespace Glimbar.Core.UiSupport;

public sealed class FrameRateTracker
{
	public const int InitialRequiredSamples = 3;

	public const int MaximumRequiredSamples = 60;

	private int _sampleCount;

	private int _requiredSamples = 3;

	public int SampleCount => _sampleCount;

	public bool ShouldReport()
	{
		if (++_sampleCount < _requiredSamples)
		{
			return false;
		}
		_sampleCount = 0;
		_requiredSamples = Math.Min(60, _requiredSamples * 2);
		return true;
	}

	public void Reset()
	{
		_sampleCount = 0;
		_requiredSamples = 3;
	}
}
