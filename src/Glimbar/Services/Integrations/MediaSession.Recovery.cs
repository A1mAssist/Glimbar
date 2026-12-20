using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Windows.Media.Control;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	private static readonly TimeSpan _managerProbeInterval = TimeSpan.FromSeconds(15);
	private static readonly TimeSpan _managerProbeCooldown = TimeSpan.FromSeconds(2);

	private int _recoveryCheckRunning;
	private long _lastManagerProbeTicks;
	private int _trackBoundaryResyncVersion;

	internal void RequestSessionRecoveryCheck()
	{
		if (_disposed) return;
		_ = Task.Run(ProbeSessionManagerAsync);
	}

	// A reused WinRT wrapper can stop reporting playback changes while still exposing
	// fresh metadata. Compare a fresh manager rarely, and replace the wrapper only on drift.
	private async Task ProbeSessionManagerAsync()
	{
		if (_disposed || Interlocked.CompareExchange(ref _recoveryCheckRunning, 1, 0) != 0)
		{
			return;
		}
		try
		{
			int refreshGeneration = Volatile.Read(ref _refreshGeneration);
			if (RecoveryBasisChanged(refreshGeneration, refreshGeneration, _refreshPending, Volatile.Read(ref _refreshScheduled))) return;
			GlobalSystemMediaTransportControlsSessionManager? manager;
			lock (_attachedSessions)
			{
				if (_disposed || _sessionManager is null || Volatile.Read(ref _managerUnhealthy) != 0) return;
				manager = _sessionManager;
			}
			long nowTicks = _clock.GetUtcNow().UtcTicks;
			long previousTicks = Interlocked.Read(ref _lastManagerProbeTicks);
			if (previousTicks != 0 && nowTicks - previousTicks < _managerProbeCooldown.Ticks) return;
			Interlocked.Exchange(ref _lastManagerProbeTicks, nowTicks);

			GlobalSystemMediaTransportControlsSessionManager sample = await GlobalSystemMediaTransportControlsSessionManager
				.RequestAsync().AsTask().WaitAsync(_commandTimeout).ConfigureAwait(false);
			if (_disposed) return;
			if (!NeedsRecovery(sample, manager)) return;

			bool replaced = false;
			lock (_attachedSessions)
			{
				if (_disposed || !ReferenceEquals(_sessionManager, manager)
					|| RecoveryBasisChanged(refreshGeneration, Volatile.Read(ref _refreshGeneration), _refreshPending, Volatile.Read(ref _refreshScheduled))) return;
				AdoptManager(sample);
				replaced = true;
			}
			if (replaced) AppLogger.Log("Media: replaced a stale Windows media session wrapper");
		}
		catch (TimeoutException)
		{
			if (!_disposed) AppLogger.Log("Media session check: Windows did not answer; keeping the current session");
		}
		catch (OperationCanceledException)
		{
			if (!_disposed) AppLogger.Log("Media session check: Windows did not answer in time");
		}
		catch (Exception exception)
		{
			if (!_disposed) AppLogger.Log("Media session check failed: " + exception.Message);
		}
		finally
		{
			Volatile.Write(ref _recoveryCheckRunning, 0);
		}
	}

	internal static bool RecoveryBasisChanged(int generationAtStart, int currentGeneration, bool refreshPending, int refreshScheduled)
	{
		return refreshPending || refreshScheduled != 0 || generationAtStart != currentGeneration;
	}

	// A wrapper can keep returning fresh metadata after its timeline has frozen.
	// Re-adopt a newly requested manager around each real track boundary so the
	// progress bar reads playback state and duration from a live wrapper.
	private void ScheduleTrackBoundaryResync()
	{
		int version = Interlocked.Increment(ref _trackBoundaryResyncVersion);
		_ = Task.Run(() => ResyncTrackBoundaryAsync(version));
	}

	private async Task ResyncTrackBoundaryAsync(int version)
	{
		try
		{
			await Task.Delay(120).ConfigureAwait(false);
			if (_disposed || version != Volatile.Read(ref _trackBoundaryResyncVersion)) return;
			GlobalSystemMediaTransportControlsSessionManager sample = await GlobalSystemMediaTransportControlsSessionManager
				.RequestAsync().AsTask().WaitAsync(_commandTimeout).ConfigureAwait(false);
			if (_disposed || version != Volatile.Read(ref _trackBoundaryResyncVersion)) return;
			lock (_attachedSessions)
			{
				if (_disposed || version != Volatile.Read(ref _trackBoundaryResyncVersion)) return;
				AdoptManager(sample);
			}
		}
		catch (TimeoutException)
		{
			if (!_disposed) AppLogger.Log("Media track resync: Windows did not answer; keeping the current session");
		}
		catch (Exception exception)
		{
			if (!_disposed) AppLogger.Log("Media track resync failed: " + exception.Message);
		}
	}

	private bool NeedsRecovery(
		GlobalSystemMediaTransportControlsSessionManager sample,
		GlobalSystemMediaTransportControlsSessionManager manager)
	{
		var fresh = new List<GlobalSystemMediaTransportControlsSession>(sample.GetSessions());
		IReadOnlyList<GlobalSystemMediaTransportControlsSession> previous;
		string? previousCurrentAppId;
		try
		{
			previous = manager.GetSessions();
			previousCurrentAppId = manager.GetCurrentSession()?.SourceAppUserModelId;
		}
		catch
		{
			return true;
		}
		if (fresh.Count != previous.Count) return true;
		string? freshCurrentAppId;
		try
		{
			freshCurrentAppId = sample.GetCurrentSession()?.SourceAppUserModelId;
		}
		catch
		{
			return true;
		}
		if (!string.Equals(freshCurrentAppId, previousCurrentAppId, StringComparison.OrdinalIgnoreCase)) return true;

		var previousFacts = new List<SessionFacts>(previous.Count);
		foreach (var item in previous) previousFacts.Add(ReadSessionFacts(item));
		var freshFacts = new List<SessionFacts>(fresh.Count);
		foreach (var item in fresh) freshFacts.Add(ReadSessionFacts(item));
		if (SessionStatesDrift(previousFacts, freshFacts)) return true;
		return SnapshotStateDrifts(freshFacts, Snapshot);
	}

	internal static bool SessionStatesDrift(IReadOnlyList<SessionFacts> previous, IReadOnlyList<SessionFacts> fresh)
	{
		if (previous.Count != fresh.Count) return true;
		var remaining = new List<SessionFacts>(previous);
		foreach (SessionFacts fact in fresh)
		{
			int index = remaining.FindIndex(candidate =>
				string.Equals(candidate.Id, fact.Id, StringComparison.OrdinalIgnoreCase) && candidate.State == fact.State);
			if (index < 0) return true;
			remaining.RemoveAt(index);
		}
		return remaining.Count != 0;
	}

	internal static bool SnapshotStateDrifts(IReadOnlyList<SessionFacts> fresh, MediaSnapshot snapshot)
	{
		if (!snapshot.HasSession) return false;
		bool matched = false;
		foreach (SessionFacts fact in fresh)
		{
			if (!string.Equals(fact.Id, snapshot.AppId, StringComparison.OrdinalIgnoreCase)) continue;
			matched = true;
			if ((fact.State == PlaybackState.Playing) != snapshot.IsPlaying) return true;
		}
		return !matched;
	}
}
