using System;
using System.Threading;

namespace Glimbar.App;

// Normal writes run outside the gate; an import takes it only for the final atomic replacement.
internal sealed class SettingsSaveQueue : IDisposable
{
	private readonly Lock _gate = new();
	private readonly Func<AppSettings, bool> _save;
	private readonly Action _failed;
	private readonly Timer _timer;
	private AppSettings? _pending;
	private bool _writing, _reported, _stopped;

	internal SettingsSaveQueue(Func<AppSettings, bool> save, Action failed)
	{
		_save = save;
		_failed = failed;
		_timer = new Timer(_ => WritePending(), null, Timeout.Infinite, Timeout.Infinite);
	}

	internal void Enqueue(AppSettings snapshot)
	{
		lock (_gate)
		{
			if (_stopped) return;
			_pending = snapshot;
			if (!_writing) _timer.Change(120, Timeout.Infinite);
		}
	}

	internal void Retry()
	{
		lock (_gate)
			if (!_stopped && !_writing && _pending != null) _timer.Change(0, Timeout.Infinite);
	}

	internal bool TryCommitImport(SettingsStore.StagedImport stage)
	{
		// The data is already flushed. Serialize only promotion with the timer's snapshot handoff.
		lock (_gate)
		{
			if (_stopped || _writing || !stage.TryCommit()) return false;
			_pending = null;
			_reported = false;
			return true;
		}
	}

	private bool TryWrite(AppSettings snapshot)
	{
		try { return _save(snapshot); }
		catch (Exception error)
		{
			AppLogger.Log($"Settings save failed ({error.GetType().Name}).");
			return false;
		}
	}

	private void WritePending()
	{
		AppSettings snapshot;
		lock (_gate)
		{
			if (_stopped || _writing || _pending is null) return;
			snapshot = _pending;
			_pending = null;
			_writing = true;
		}
		bool saved = TryWrite(snapshot);
		bool notify;
		lock (_gate)
		{
			_writing = false;
			if (!saved) _pending ??= snapshot;
			if (_stopped) return;
			if (_pending != null) _timer.Change(saved ? 120 : 5000, Timeout.Infinite);
			notify = !saved && !_reported;
			_reported = !saved;
		}
		if (notify) _failed();
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_stopped) return;
			_stopped = true;
		}
		// Drain an in-flight write first, including its result, then persist the last edit.
		_timer.DisposeAsync().AsTask().GetAwaiter().GetResult();
		if (_pending is { } latest && !TryWrite(latest))
			AppLogger.Log("Settings still could not be saved at shutdown.");
	}
}
