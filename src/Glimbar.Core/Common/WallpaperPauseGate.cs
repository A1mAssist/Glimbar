using System.Collections.Generic;

namespace Glimbar.Core.Common;

public sealed class WallpaperPauseGate
{
	public const int MaxPausesPerWindow = 5;

	public const double PauseWindowSeconds = 60.0;

	private readonly Queue<double> _pauseTimes = new Queue<double>();

	public int TotalPauseCount { get; private set; }

	public bool TryBeginPause(double nowSeconds)
	{
		while (_pauseTimes.Count > 0 && nowSeconds - _pauseTimes.Peek() >= PauseWindowSeconds)
		{
			_pauseTimes.Dequeue();
		}
		if (_pauseTimes.Count >= MaxPausesPerWindow)
		{
			return false;
		}
		_pauseTimes.Enqueue(nowSeconds);
		TotalPauseCount++;
		return true;
	}
}
