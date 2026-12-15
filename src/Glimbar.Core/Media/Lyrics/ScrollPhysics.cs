using System;

namespace Glimbar.Core.Media.Lyrics;

public sealed class ScrollPhysics
{
	private const double HeavyFrameRatio = 0.7;
	private const double LightFrameRatio = 0.3;
	private const int HistorySize = 12;
	private const int HeavyFramesToThrottle = 9;
	private const int LightFramesToRecover = 90;
	private const int InitialHoldFrames = 900;
	private const int MaximumHoldFrames = 7200;
	private const int FullRateTrialFrames = 60;

	private readonly bool[] _heavyFrames = new bool[HistorySize];
	private int _historyIndex;
	private int _historyCount;
	private int _heavyFrameCount;
	private int _consecutiveLightFrames;
	private int _heldFrames;
	private int _holdLimit = InitialHoldFrames;
	private int _fullRateTrialFrame;

	public int ThrottleLevel { get; private set; }

	public bool IsThrottled() => ThrottleLevel > 0;

	public bool IsFullRateTrialActive() => _fullRateTrialFrame > 0;

	public void ObserveFrame(double deltaSeconds, double frameRate, int substeps)
	{
		// The render loop supplies draw time in milliseconds despite the original parameter name.
		double frameMs = deltaSeconds;
		if (frameMs < 0 || frameRate <= 0 || double.IsNaN(frameMs) || double.IsNaN(frameRate))
			return;

		double budgetMs = 1000.0 / frameRate * Math.Max(1, substeps);
		RecordFrame(frameMs > budgetMs * HeavyFrameRatio);
		_consecutiveLightFrames = frameMs < budgetMs * LightFrameRatio ? _consecutiveLightFrames + 1 : 0;

		if (ThrottleLevel == 0)
		{
			if (_historyCount == HistorySize && _heavyFrameCount >= HeavyFramesToThrottle)
			{
				// When a full-rate trial fails, wait longer before trying again.
				_holdLimit = _fullRateTrialFrame > 0 ? Math.Min(_holdLimit * 2, MaximumHoldFrames) : InitialHoldFrames;
				ThrottleLevel = 1;
				_heldFrames = 0;
				_fullRateTrialFrame = 0;
				ResetHistory();
			}
			else if (_fullRateTrialFrame > 0 && ++_fullRateTrialFrame > FullRateTrialFrames)
			{
				_fullRateTrialFrame = 0;
			}
			return;
		}

		if (_consecutiveLightFrames >= LightFramesToRecover)
		{
			ThrottleLevel = 0;
			ResetHistory();
		}
		else if (++_heldFrames >= _holdLimit)
		{
			ThrottleLevel = 0;
			_fullRateTrialFrame = 1;
			ResetHistory();
		}
	}

	public int GetSubsteps(int baseSubsteps) => Math.Clamp(Math.Max(1, baseSubsteps) * (1 + ThrottleLevel), 1, 4);

	private void RecordFrame(bool heavy)
	{
		if (_historyCount < HistorySize)
			_historyCount++;
		else if (_heavyFrames[_historyIndex])
			_heavyFrameCount--;

		_heavyFrames[_historyIndex] = heavy;
		if (heavy)
			_heavyFrameCount++;
		_historyIndex = (_historyIndex + 1) % HistorySize;
	}

	private void ResetHistory()
	{
		Array.Clear(_heavyFrames);
		_historyIndex = 0;
		_historyCount = 0;
		_heavyFrameCount = 0;
		_consecutiveLightFrames = 0;
	}
}
