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
			using var timeout = new CancellationTokenSource(_commandTimeout);
			if (!await NeedsRecoveryAsync(sample, manager, timeout.Token).ConfigureAwait(false)) return;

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

	private async Task<bool> NeedsRecoveryAsync(
		GlobalSystemMediaTransportControlsSessionManager sample,
		GlobalSystemMediaTransportControlsSessionManager manager,
		CancellationToken token)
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

		var remaining = new List<SessionFacts>(previous.Count);
		foreach (var item in previous) remaining.Add(ReadSessionFacts(item));
		var snapshot = Snapshot;
		var matching = new List<GlobalSystemMediaTransportControlsSession>();
		foreach (var session in fresh)
		{
			var facts = ReadSessionFacts(session);
			if (!remaining.Remove(facts)) return true;
			if (string.Equals(session.SourceAppUserModelId, snapshot.AppId, StringComparison.OrdinalIgnoreCase))
				matching.Add(session);
		}
		if (matching.Count == 0) return snapshot.HasSession;
		if (!snapshot.HasSession) return true;
		if (!snapshot.IsPlaying && matching.Exists(session => ReadSessionFacts(session).State == PlaybackState.Playing))
			return true;
		foreach (var session in matching)
		{
			if (!await SessionDriftsAsync(session, snapshot, token).ConfigureAwait(false))
				return false;
		}
		return true;
	}

	private static async Task<bool> SessionDriftsAsync(
		GlobalSystemMediaTransportControlsSession session,
		MediaSnapshot snapshot,
		CancellationToken token)
	{
		SessionFacts facts = ReadSessionFacts(session);
		if ((facts.State == PlaybackState.Playing) != snapshot.IsPlaying) return true;
		GlobalSystemMediaTransportControlsSessionMediaProperties? properties =
			await session.TryGetMediaPropertiesAsync().AsTask(token).WaitAsync(token).ConfigureAwait(false);
		if (properties == null) return false;
		GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline = session.GetTimelineProperties();
		return SessionDataDrifts(facts, properties.Title, properties.Artist, properties.AlbumTitle,
			timeline is not null,
			timeline?.StartTime ?? TimeSpan.Zero,
			timeline?.EndTime ?? TimeSpan.Zero,
			timeline?.Position ?? TimeSpan.Zero,
			timeline?.LastUpdatedTime ?? default,
			snapshot);
	}

	internal static bool SessionDataDrifts(
		SessionFacts facts,
		string? title,
		string? artist,
		string? album,
		bool hasTimeline,
		TimeSpan timelineStart,
		TimeSpan timelineEnd,
		TimeSpan timelinePosition,
		DateTimeOffset timelineUpdated,
		MediaSnapshot snapshot)
	{
		if ((facts.State == PlaybackState.Playing) != snapshot.IsPlaying) return true;
		if (title is null) return false;
		if (snapshot.Title != title || snapshot.Artist != artist || snapshot.Album != album) return true;
		if (!hasTimeline) return false;
		TimeSpan duration = timelineEnd - timelineStart;
		if (duration <= TimeSpan.Zero) return false;
		if (duration != snapshot.Timeline.Duration) return true;
		if (timelineUpdated <= snapshot.Timeline.LastUpdated) return false;
		TimeSpan freshPosition = timelinePosition - timelineStart;
		TimeSpan shownPosition = snapshot.Timeline.GetPosition(timelineUpdated);
		return (freshPosition - shownPosition).Duration() > TimeSpan.FromSeconds(1);
	}
}
