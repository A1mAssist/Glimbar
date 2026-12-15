using System;

namespace Glimbar.Core.Common;

public sealed class WallpaperRetryBackoff
{
	public const int MaxAttempts = 3;

	public const double RetryDelaySeconds = 30.0;

	public const double MaxRetryDelaySeconds = 300.0;

	public const double ActiveResetSeconds = 60.0;

	private const double _maxTickDeltaSeconds = 5.0;

	private string _lastSource = "";

	private double _nextAttemptSeconds;

	private double _activeSeconds;

	private double _lastTickSeconds = -1.0;

	public int FailureCount { get; private set; }

	public string? LastError { get; private set; }

	public bool HasPlayedSuccessfully { get; private set; }

	public bool HasExhaustedStartupRetries()
	{
		if (FailureCount >= 3)
		{
			return !HasPlayedSuccessfully;
		}
		return false;
	}

	public void ResetForSource(string source, double nowSeconds)
	{
		if (!(source == _lastSource))
		{
			_lastSource = source;
			FailureCount = 0;
			LastError = null;
			HasPlayedSuccessfully = false;
			_nextAttemptSeconds = nowSeconds;
			_activeSeconds = 0.0;
			_lastTickSeconds = -1.0;
		}
	}

	public void RecordFailure(string source, string message, double nowSeconds)
	{
		ResetForSource(source, nowSeconds);
		FailureCount = Math.Min(3, FailureCount + 1);
		LastError = message;
		_activeSeconds = 0.0;
		_lastTickSeconds = -1.0;
		_nextAttemptSeconds = nowSeconds + ((FailureCount >= 3 && HasPlayedSuccessfully) ? 300.0 : 30.0);
	}

	public void Observe(double nowSeconds, bool active)
	{
		if (!active)
		{
			_lastTickSeconds = -1.0;
			return;
		}
		if (_lastTickSeconds >= 0.0)
		{
			_activeSeconds += Math.Clamp(nowSeconds - _lastTickSeconds, 0.0, 5.0);
		}
		_lastTickSeconds = nowSeconds;
		if (!(_activeSeconds < 60.0))
		{
			HasPlayedSuccessfully = true;
			FailureCount = 0;
			LastError = null;
		}
	}

	public bool ShouldAttempt(double nowSeconds)
	{
		if (!HasExhaustedStartupRetries())
		{
			return nowSeconds >= _nextAttemptSeconds;
		}
		return false;
	}
}
