using System;

namespace Glimbar.Core.Common;

public static class FrameScheduling
{
	public const uint DormantTaskbarPollDelayMs = 100u;
	public const uint DormantFocusTimerDelayMs = 250u;
	public const uint DormantIdleDelayMs = 1000u;

	public static uint AnimationDelay(bool drewFrame, bool skippedFrame) =>
		drewFrame ? 0u : skippedFrame ? 4u : 2u;

	// A message or another surface's vsync can end the wait early. Advance only the due clock.
	public static bool AdvanceAnimation(ref double nextAt, double now, double interval)
	{
		if (nextAt > now + interval) nextAt = now + interval;
		if (now < nextAt - 0.001) return false;
		nextAt += interval;
		if (nextAt <= now + 0.001) nextAt = now + interval;
		return true;
	}

	public static uint IdleDelay(bool pointerNearby, double hudRemaining)
	{
		uint delay = pointerNearby ? 50u : 100u;
		return hudRemaining > 0 ? LimitDelay(delay, hudRemaining) : delay;
	}

	public static uint VisibleIdleDelay(
		bool pointerNearby,
		double hudRemaining,
		double? periodicRemaining,
		bool hiddenTaskbarPoll,
		uint idleFaceDelay,
		uint idleFaceMediaDelay,
		uint snowDelay,
		bool flyoutAdjusting,
		double? interactionRemaining = null,
		bool eventDrivenIdle = false)
	{
		uint delay = eventDrivenIdle && !pointerNearby && hudRemaining <= 0 ? 250u : IdleDelay(pointerNearby, hudRemaining);
		if (periodicRemaining is double periodic)
			delay = LimitDelay(delay, periodic);
		if (interactionRemaining is double interaction)
			delay = LimitDelay(delay, interaction);
		if (hiddenTaskbarPoll)
			delay = Math.Min(delay, DormantTaskbarPollDelayMs);
		delay = Math.Min(delay, idleFaceDelay);
		delay = Math.Min(delay, idleFaceMediaDelay);
		delay = Math.Min(delay, snowDelay);
		return flyoutAdjusting ? Math.Min(delay, 30u) : delay;
	}

	public static uint DormantDelay(bool hiddenTaskbarPoll, bool focusRunning, double hudRemaining)
	{
		if (hiddenTaskbarPoll)
			return DormantTaskbarPollDelayMs;
		if (focusRunning)
			return DormantFocusTimerDelayMs;
		return hudRemaining > 0 ? LimitDelay(DormantIdleDelayMs, hudRemaining) : DormantIdleDelayMs;
	}

	public static uint LimitDelay(uint delay, double seconds) =>
		(uint)Math.Clamp(seconds * 1000, 1, delay);
}

public sealed class MaintenanceCadence
{
	private readonly double _intervalSeconds;
	private double _nextDueSeconds = double.NegativeInfinity;
	private bool _invalidated;

	public MaintenanceCadence(double intervalSeconds)
	{
		if (!double.IsFinite(intervalSeconds) || intervalSeconds <= 0)
			throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
		_intervalSeconds = intervalSeconds;
	}

	public bool IsDue(double nowSeconds) => _invalidated || nowSeconds >= _nextDueSeconds;

	public bool Consume(double nowSeconds, bool invalidated = false)
	{
		if (invalidated)
			_invalidated = true;
		if (!IsDue(nowSeconds))
			return false;
		_invalidated = false;
		_nextDueSeconds = nowSeconds + _intervalSeconds;
		return true;
	}

	public void Invalidate() => _invalidated = true;
}

public sealed class ScreenshotSessionCadence
{
	public const double BurstIntervalSeconds = 0.1;
	public const double BurstWindowSeconds = 1.0;
	public const double IdleIntervalSeconds = 1.0;

	private nint _foregroundWindow;
	private nint _lastScannedForeground;
	private bool _hasForeground;
	private bool _hasScanned;
	private double _burstUntilSeconds = double.NegativeInfinity;
	private double _nextScanSeconds = double.NegativeInfinity;

	public bool InBurst(double nowSeconds) => nowSeconds < _burstUntilSeconds;

	public bool ObserveForeground(double nowSeconds, nint foregroundWindow)
	{
		if (_hasForeground && foregroundWindow == _foregroundWindow)
			return false;
		_hasForeground = true;
		_foregroundWindow = foregroundWindow;
		_burstUntilSeconds = nowSeconds + BurstWindowSeconds;
		// A forced foreground callback may already have scanned this new foreground.
		_nextScanSeconds = !_hasScanned || foregroundWindow != _lastScannedForeground
			? nowSeconds
			: Math.Min(_nextScanSeconds, nowSeconds + BurstIntervalSeconds);
		return true;
	}

	public bool TryBeginScan(double nowSeconds, bool force, nint foregroundWindow)
	{
		if (!force && nowSeconds < _nextScanSeconds)
			return false;
		_nextScanSeconds = nowSeconds
			+ (InBurst(nowSeconds) ? BurstIntervalSeconds : IdleIntervalSeconds);
		_lastScannedForeground = foregroundWindow;
		_hasScanned = true;
		return true;
	}
}
