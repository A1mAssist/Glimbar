using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckPollDispatcher(Action<string> deliver, Func<TimeSpan, Action, IDisposable> schedule)
{
	public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(20L);

	// Host input and the matching state change must commit together. Never hold the
	// timer lock while calling the host or waiting for an input operation to finish.
	internal object InputGate { get; } = new();
	private readonly object _gate = new();
	private readonly Dictionary<string, long> _targets = new();
	private long _nextPress;

	private IDisposable? _timer;

	private int _generation;

	public void Refresh(string target)
	{
		lock (_gate)
		{
			_targets[target] = ++_nextPress;
			ScheduleTimer();
		}
	}

	public void Flush(string target)
	{
		lock (_gate)
		{
			_targets.Remove(target);
			if (_targets.Count == 0)
			{
				StopTimer();
			}
		}
	}

	public void RestartTimerIfPending()
	{
		lock (_gate)
		{
			if (_targets.Count > 0)
			{
				ScheduleTimer();
			}
		}
	}

	public void DispatchPendingTargets() => Dispatch(null);

	private void Dispatch(int? generation)
	{
		KeyValuePair<string, long>[] pending;
		int dispatchGeneration;
		lock (InputGate)
		lock (_gate)
		{
			if (generation.HasValue && generation != _generation)
				return;
			pending = _targets.ToArray();
			StopTimer();
			dispatchGeneration = _generation;
		}
		foreach (var (target, press) in pending)
		{
			lock (InputGate)
			{
				lock (_gate)
				{
					// Movement may have renewed the idle timeout between releases.
					if (generation.HasValue && dispatchGeneration != _generation)
						return;
					if (!_targets.TryGetValue(target, out long current) || current != press)
						continue;
					_targets.Remove(target);
				}
				deliver(target);
			}
		}
	}

	private void StopTimer()
	{
		_generation++;
		_timer?.Dispose();
		_timer = null;
	}

	private void ScheduleTimer()
	{
		StopTimer();
		int generation = _generation;
		_timer = schedule(PollInterval, () => Dispatch(generation));
	}
}
