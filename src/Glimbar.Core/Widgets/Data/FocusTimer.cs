using System;

namespace Glimbar.Core.Widgets.Data;

public sealed class FocusTimer
{
	private double _endAt;

	private double _remainingAtPause;

	public TimerPhase Phase { get; private set; }

	public bool IsPaused { get; private set; }

	public int FocusSeconds { get; set; } = 1500;

	public int BreakSeconds { get; set; } = 300;

	public int CompletedSessions { get; private set; }

	public const int MinimumMinutes = 1;

	public const int MaximumMinutes = 180;

	public bool IsRunning() => IsActive() && !IsPaused;

	public bool IsActive() => Phase != TimerPhase.Idle;

	public int PhaseDuration => Phase == TimerPhase.Break ? BreakSeconds : FocusSeconds;

	public void Start(double now, TimerPhase phase = TimerPhase.Focus)
	{
		Phase = phase;
		IsPaused = false;
		_endAt = now + PhaseDuration;
	}

	public void Pause(double now)
	{
		if (IsRunning())
		{
			_remainingAtPause = Math.Max(0.0, _endAt - now);
			IsPaused = true;
		}
	}

	public void Resume(double now)
	{
		if (Phase != TimerPhase.Idle && IsPaused)
		{
			IsPaused = false;
			_endAt = now + _remainingAtPause;
		}
	}

	public void Toggle(double now)
	{
		if (Phase == TimerPhase.Idle)
		{
			Start(now, TimerPhase.Focus);
		}
		else if (IsPaused)
		{
			Resume(now);
		}
		else
		{
			Pause(now);
		}
	}

	public void Reset()
	{
		Phase = TimerPhase.Idle;
		IsPaused = false;
		CompletedSessions = 0;
	}

	public double GetRemaining(double now)
	{
		if (Phase == TimerPhase.Idle)
		{
			return FocusSeconds;
		}
		if (IsPaused)
		{
			return _remainingAtPause;
		}
		return Math.Max(0.0, _endAt - now);
	}

	public float GetProgress(double now) => PhaseDuration > 0 ? 1f - (float)(GetRemaining(now) / PhaseDuration) : 1f;

	public TimerPhase? Advance(double now)
	{
		if (!IsRunning() || now < _endAt)
		{
			return null;
		}
		TimerPhase completed = Phase;
		if (completed == TimerPhase.Focus)
		{
			CompletedSessions++;
			Start(now, TimerPhase.Break);
		}
		else
		{
			Phase = TimerPhase.Idle;
		}
		return completed;
	}

	public static int RoundMinutes(int minutes, bool roundUp)
	{
		minutes = Math.Clamp(minutes, MinimumMinutes, MaximumMinutes);
		// At 10 and 60 the increment belongs to the higher range and the decrement to the lower.
		int anchor = roundUp ? minutes : minutes - 1;
		int step = anchor < 10 ? 1 : anchor < 60 ? 5 : 15;
		int lower = anchor / step * step;
		return Math.Clamp(roundUp ? lower + step : lower, MinimumMinutes, MaximumMinutes);
	}

	private (int Seconds, string? Text) _display;

	public string GetRemainingText(double now)
	{
		int seconds = DisplaySeconds(GetRemaining(now));
		if (_display.Text is null || _display.Seconds != seconds)
			_display = (seconds, FormatSeconds(seconds));
		return _display.Text;
	}

	public static string FormatDuration(double seconds) => FormatSeconds(DisplaySeconds(seconds));

	private static int DisplaySeconds(double seconds) => (int)Math.Ceiling(Math.Max(0, seconds));

	private static string FormatSeconds(int remaining) => $"{remaining / 60:00}:{remaining % 60:00}";
}
