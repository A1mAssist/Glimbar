using System;
using System.Diagnostics;

namespace Glimbar.Core.Media.Lyrics;

public sealed class ScrollPhysics
{
	private const int HistorySize = 12;
	private const int HeavyFramesToThrottle = 9;
	private const double OverloadSeconds = 0.15;
	private const double RecoverySeconds = 0.25;
	private const double InitialHoldSeconds = 2;
	private const double MaximumHoldSeconds = 8;

	private readonly bool[] _heavyFrames = new bool[HistorySize];
	private int _historyIndex;
	private int _historyCount;
	private int _heavyFrameCount;
	private double _lastSample = double.NegativeInfinity;
	private double _streakStart = double.NaN;
	private double _holdSeconds = InitialHoldSeconds;
	private double _retryAt;
	private double _trialUntil;
	private bool _interactive;

	public int ThrottleLevel { get; private set; }

	public bool IsThrottled() => ThrottleLevel > 0;

	public bool IsFullRateTrialActive() => _trialUntil > 0 && _trialUntil > _lastSample;

	public int GetSubsteps(int baseSubsteps, double nowSeconds, bool interactive)
	{
		// Don't carry a background animation's budget into the first interactive frame.
		if (nowSeconds - _lastSample > 0.5 || (interactive && !_interactive))
		{
			ThrottleLevel = 0;
			_trialUntil = 0;
			ResetHistory();
		}
		_interactive = interactive;
		return GetSubsteps(baseSubsteps);
	}

	public void ObserveFrame(double deltaSeconds, double frameRate, int substeps) =>
		ObserveFrame(deltaSeconds, 1000.0 * Math.Max(1, substeps) / frameRate,
			Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, missed: false);

	public void ObserveFrame(double frameMs, double budgetMs, double nowSeconds, bool missed)
	{
		if (frameMs < 0 || budgetMs <= 0 || !double.IsFinite(frameMs) || !double.IsFinite(budgetMs) || !double.IsFinite(nowSeconds))
			return;

		_lastSample = nowSeconds;
		if (!IsThrottled())
		{
			RecordFrame(missed || frameMs > budgetMs);
			if (!Sustained(_historyCount == HistorySize && _heavyFrameCount >= HeavyFramesToThrottle, nowSeconds, OverloadSeconds))
				return;
			_holdSeconds = IsFullRateTrialActive() ? Math.Min(_holdSeconds * 2, MaximumHoldSeconds) : InitialHoldSeconds;
			ThrottleLevel = 1;
			_retryAt = nowSeconds + _holdSeconds;
			_trialUntil = 0;
			ResetHistory();
			return;
		}

		bool recovered = Sustained(!missed && frameMs < budgetMs * 0.7, nowSeconds, RecoverySeconds);
		if (!recovered && nowSeconds < _retryAt) return;
		ThrottleLevel = 0;
		_trialUntil = recovered ? 0 : nowSeconds + 1;
		ResetHistory();
	}

	private bool Sustained(bool matches, double now, double duration)
	{
		if (!matches) _streakStart = double.NaN;
		else if (double.IsNaN(_streakStart)) _streakStart = now;
		return now - _streakStart >= duration;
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
		_historyIndex = 0;
		_historyCount = 0;
		_heavyFrameCount = 0;
		_streakStart = double.NaN;
	}
}
