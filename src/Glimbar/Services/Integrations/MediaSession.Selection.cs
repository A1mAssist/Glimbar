using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Media.NetEase;
using Windows.Media.Control;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	private readonly record struct SourceCandidate(GlobalSystemMediaTransportControlsSession? Session, bool UseNetease, SessionFacts Facts);

	public void SetSourceFilter(string mode, IReadOnlyList<string> apps)
	{
		MediaSourceFilter nextFilter = new MediaSourceFilter(AppDisplayNameMap.NormalizeFilterMode(mode), apps);
		MediaSourceFilter currentFilter = _sourceFilter;
		if (!(currentFilter.Mode == nextFilter.Mode) || !currentFilter.Apps.SequenceEqual(nextFilter.Apps, StringComparer.OrdinalIgnoreCase))
		{
			_sourceFilter = nextFilter;
			RefreshSessions();
		}
	}

	public IReadOnlyList<string> GetSeenAppIds()
	{
		lock (_seenAppIds)
		{
			return Array.AsReadOnly<string>(_seenAppIds.ToArray());
		}
	}

	private void RefreshSessions()
	{
		lock (_attachedSessions)
		{
			SelectSession(_sessionManager);
		}
	}

	private void SelectSession(GlobalSystemMediaTransportControlsSessionManager? manager)
	{
		if (_disposed)
		{
			return;
		}
		try
		{
			// Select the exact wrappers that own the playback and timeline handlers.
			IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = _attachedSessions;
			if (_demoTitleFilter.Length > 0)
			{
				SetCurrentSource(FindDemoSession(sessions), false);
				return;
			}
			MediaSourceFilter filter = _sourceFilter;
			List<SourceCandidate> candidates = new List<SourceCandidate>(sessions.Count + 1);
			List<SessionSeen> excluded = new List<SessionSeen>();
			NetEasePlaybackSnapshot? netease = _netease.GetSnapshot(_clock.GetUtcNow());
			if (netease is not null)
			{
				lock (_seenAppIds)
				{
					_seenAppIds.Add(NetEaseMediaSource.AppId);
				}
			}
			bool useNetease = netease is not null;
			foreach (GlobalSystemMediaTransportControlsSession session in sessions)
			{
				string appId = session.SourceAppUserModelId ?? "";
				if (appId.Length > 0)
				{
					lock (_seenAppIds)
					{
						_seenAppIds.Add(appId);
					}
				}
				SessionFacts sessionFacts = ReadSessionFacts(session);
				if (!AppDisplayNameMap.MatchesFilter(filter.Mode, filter.Apps, appId))
				{
					excluded.Add(new SessionSeen(appId, sessionFacts.State));
				}
				else if (!(useNetease && NetEaseMediaSource.IsNetEaseAppId(appId)))
				{
					candidates.Add(new SourceCandidate(session, false, sessionFacts));
				}
			}
			if (useNetease)
			{
				PlaybackState state = netease!.IsPlaying ? PlaybackState.Playing : PlaybackState.Paused;
				SessionFacts fallbackFacts = new SessionFacts(NetEaseMediaSource.AppId, state, netease.Duration > TimeSpan.Zero, true, true);
				if (AppDisplayNameMap.MatchesFilter(filter.Mode, filter.Apps, NetEaseMediaSource.AppId))
				{
					candidates.Add(new SourceCandidate(null, true, fallbackFacts));
				}
				else
				{
					excluded.Add(new SessionSeen(NetEaseMediaSource.AppId, state));
				}
			}
			if (candidates.Count == 0)
			{
				LogSessionChanges(Array.Empty<SessionSeen>(), excluded, null);
				SetCurrentSource(null, false);
				return;
			}
			string currentAppId;
			try
			{
				currentAppId = manager?.GetCurrentSession()?.SourceAppUserModelId ?? "";
			}
			catch
			{
				currentAppId = "";
			}
			string preferredAppId = useNetease && NetEaseMediaSource.IsNetEaseAppId(currentAppId)
				? NetEaseMediaSource.AppId : currentAppId;
			SessionFacts[] facts = new SessionFacts[candidates.Count];
			for (int index = 0; index < candidates.Count; index++)
			{
				facts[index] = candidates[index].Facts;
			}
			DateTime utcNow = DateTime.UtcNow;
			PlayHistory history = _playHistory.Update(facts, preferredAppId, utcNow);
			_playHistory = history;
			int selectedIndex = SessionPicker.Select(facts, preferredAppId, history.Last, history.GetResumeAppId(utcNow));
			var included = facts.Select(fact => new SessionSeen(fact.Id, fact.State)).ToList();
			LogSessionChanges(included.AsReadOnly(), excluded, (selectedIndex >= 0) ? facts[selectedIndex].Id : null);
			if (selectedIndex >= 0)
			{
				SourceCandidate selected = candidates[selectedIndex];
				SetCurrentSource(selected.Session, selected.UseNetease);
			}
			else
			{
				SetCurrentSource(null, false);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Media select: " + exception.Message);
		}
	}

	private void LogSessionChanges(IReadOnlyList<SessionSeen> filtered, IReadOnlyList<SessionSeen> excluded, string? shown)
	{
		string diagnosticKey = string.Join("|", filtered.Select((SessionSeen filteredSession) => filteredSession.Id)) + "#" + string.Join("|", excluded.Select((SessionSeen excludedSession) => excludedSession.Id)) + "#" + shown;
		lock (_diagnosticLock)
		{
			if (diagnosticKey == _lastDiagnosticKey)
			{
				return;
			}
			_lastDiagnosticKey = diagnosticKey;
		}
		AppLogger.Log(MediaDiagnostics.Describe(filtered, excluded, shown));
	}

	private static GlobalSystemMediaTransportControlsSession? FindDemoSession(IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
	{
		foreach (GlobalSystemMediaTransportControlsSession session in sessions)
		{
			try
			{
				Task<GlobalSystemMediaTransportControlsSessionMediaProperties> propertiesTask = session.TryGetMediaPropertiesAsync().AsTask();
				if (propertiesTask.Wait(_commandTimeout))
				{
					GlobalSystemMediaTransportControlsSessionMediaProperties properties = propertiesTask.Result;
					if (properties is not null && properties.Title?.Contains(_demoTitleFilter, StringComparison.OrdinalIgnoreCase) == true)
					{
						return session;
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Media demo title: " + exception.Message);
			}
		}
		return null;
	}

	private static SessionFacts ReadSessionFacts(GlobalSystemMediaTransportControlsSession session)
	{
		try
		{
			GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo = session.GetPlaybackInfo();
			GlobalSystemMediaTransportControlsSessionPlaybackControls controls = playbackInfo.Controls;
			return new SessionFacts(session.SourceAppUserModelId ?? "", ToPlaybackState(playbackInfo.PlaybackStatus), controls.IsPlaybackPositionEnabled, controls.IsNextEnabled, controls.IsPauseEnabled);
		}
		catch
		{
			return new SessionFacts(session.SourceAppUserModelId ?? "", PlaybackState.Closed, false, false, false);
		}
	}

	private static PlaybackState ToPlaybackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus status)
	{
		return status switch
		{
			GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackState.Playing,
			GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackState.Paused,
			GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => PlaybackState.Stopped,
			GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => PlaybackState.Changing,
			GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => PlaybackState.Opened,
			_ => PlaybackState.Closed,
		};
	}
}
