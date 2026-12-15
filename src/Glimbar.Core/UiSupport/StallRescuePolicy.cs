using System;
using Glimbar.Core.Diagnostics;

namespace Glimbar.Core.UiSupport;

public sealed class StallRescuePolicy(int previousRestarts)
{
	public const double SoftwareFallbackSeconds = 20;
	public const double RestartThresholdSeconds = 60;
	public const int MaximumRescueAttempts = 2;

	private double _stallStartSeconds = double.NaN;
	private bool _processorRescueAttempted;
	private bool _restartAttempted;

	public double ElapsedSeconds(double nowSeconds) => double.IsNaN(_stallStartSeconds)
		? 0 : Math.Max(0, nowSeconds - _stallStartSeconds);

	public static bool IsRescueException(int hresult) =>
		hresult is >= -2005270523 and <= -2005270521 or -2005270496;

	public void ClearStall()
	{
		_stallStartSeconds = double.NaN;
		_processorRescueAttempted = false;
	}

	public RescueStep NextStep(double nowSeconds, bool usingSoftware, bool fullscreen)
	{
		if (double.IsNaN(_stallStartSeconds) || nowSeconds < _stallStartSeconds) _stallStartSeconds = nowSeconds;
		double elapsed = ElapsedSeconds(nowSeconds);
		if (elapsed < SoftwareFallbackSeconds) return RescueStep.Wait;
		if (!usingSoftware && !_processorRescueAttempted)
		{
			_processorRescueAttempted = true;
			return RescueStep.Processor;
		}
		if (elapsed < RestartThresholdSeconds || fullscreen || _restartAttempted || previousRestarts >= MaximumRescueAttempts)
			return RescueStep.Wait;
		_restartAttempted = true;
		return RescueStep.Restart;
	}
}
