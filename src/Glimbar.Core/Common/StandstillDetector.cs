using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public sealed class StandstillDetector
{
	public const double StillSeconds = 10.0;

	public const int MaxRestarts = 2;

	private double _stillSinceSeconds = -1.0;

	private bool _reported;

	private int _restartCount;

	public StandstillLook Observe(double nowSeconds, bool playing, bool frameAdvanced, int framesInHand, double fps)
	{
		if (frameAdvanced)
		{
			_restartCount = 0;
		}
		if (!playing | frameAdvanced)
		{
			_stillSinceSeconds = -1.0;
			_reported = false;
			return default;
		}
		if (_stillSinceSeconds < 0.0)
		{
			_stillSinceSeconds = nowSeconds;
		}
		double elapsedSeconds = nowSeconds - _stillSinceSeconds;
		if (_reported || elapsedSeconds < StillSeconds)
		{
			return default;
		}
		if (framesInHand > 0 && fps > 0.0 && 1.0 / fps >= 5.0)
		{
			_reported = true;
			return new StandstillLook(StandstillStep.Say, elapsedSeconds);
		}
		if (_restartCount >= MaxRestarts)
		{
			_restartCount = 0;
			_stillSinceSeconds = -1.0;
			return new StandstillLook(StandstillStep.Fail, elapsedSeconds);
		}
		_restartCount++;
		_stillSinceSeconds = nowSeconds;
		return new StandstillLook(StandstillStep.Restart, elapsedSeconds);
	}
}
