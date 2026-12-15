using System;

namespace Glimbar.Core.Common;

public sealed class FramePacer
{
	public const long DefaultFrameIntervalTicks = 333333L;

	private long _pausedDebtTicks;

	private long _scheduledTicks;

	private long _pausedAtTicks;

	private long _frameIntervalTicks = DefaultFrameIntervalTicks;

	private bool _isPaused;

	public long LastPauseAdjustmentTicks { get; private set; }

	public void Pause()
	{
		_isPaused = true;
		_pausedAtTicks = _scheduledTicks;
		_scheduledTicks = 0L;
	}

	public long Advance(long nowTicks, long intervalTicks)
	{
		if (_isPaused)
		{
			_isPaused = false;
			long adjustment = _pausedAtTicks - nowTicks;
			if (adjustment > 0)
			{
				_pausedDebtTicks += adjustment;
				LastPauseAdjustmentTicks = adjustment;
			}
		}
		if (intervalTicks > 0)
		{
			_frameIntervalTicks = intervalTicks;
		}
		_scheduledTicks = Math.Max(_scheduledTicks, nowTicks + _frameIntervalTicks);
		return _pausedDebtTicks + nowTicks;
	}
}
