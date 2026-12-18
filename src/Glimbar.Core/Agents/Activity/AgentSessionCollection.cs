using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

public sealed class AgentSessionCollection
{
	public static readonly TimeSpan DoneResetDelay = TimeSpan.FromSeconds(4);
	public static readonly TimeSpan WorkingStaleTimeout = TimeSpan.FromMinutes(10);
	public static readonly TimeSpan SessionMaxAge = TimeSpan.FromHours(3);
	public const int MaxSessions = 8;
	public static readonly AgentSessionCollection Empty = new([]);

	private readonly AgentSession[] _sessions;
	public IReadOnlyList<AgentSession> Sessions { get; }
	public AgentSession? Lead
	{
		get
		{
			// Same order as Ranked: urgency, then newest event, without sorting on every render tick.
			AgentSession? lead = null;
			int urgency = int.MaxValue;
			foreach (var session in _sessions)
			{
				if (session.State == AgentState.Listening) continue;
				int candidateUrgency = session.Urgency;
				if (lead == null || candidateUrgency < urgency ||
					(candidateUrgency == urgency && session.LastEvent > lead.LastEvent))
				{
					lead = session;
					urgency = candidateUrgency;
				}
			}
			return lead;
		}
	}
	public IReadOnlyList<AgentSession> Ranked => Sessions.OrderBy(session => session.Urgency)
		.ThenByDescending(session => session.LastEvent).ToList().AsReadOnly();

	private AgentSessionCollection(AgentSession[] sessions)
	{
		_sessions = sessions;
		Sessions = Array.AsReadOnly(sessions);
	}

	public bool HasWaitingSession() => Sessions.Any(session => session.State == AgentState.Waiting);

	private sealed record PanelOrder((int Rank, DateTimeOffset Time)[] Keys, IReadOnlyList<AgentSession> Rows);
	private volatile PanelOrder? _panelOrder;

	// In the panel, unread completions stay above working sessions even after the pill resets.
	private static int PanelRank(AgentSession session, IReadOnlyCollection<string>? unseen) => session.State switch
	{
		AgentState.Waiting => 0,
		AgentState.Error => 1,
		AgentState.Done => 2,
		AgentState.Listening when unseen?.Contains(session.Key) == true => 2,
		AgentState.Working => 3,
		AgentState.Unknown => 4,
		_ => 5
	};

	public IReadOnlyList<AgentSession> OrderByUnseen(IReadOnlyCollection<string>? unseen)
	{
		if (_sessions.Length < 2) return Sessions;
		// Both session fields and the caller's unseen set can change in place.
		// Compare the actual sort keys and retain only the latest read-only order.
		var cached = _panelOrder;
		if (cached != null)
		{
			int i = 0;
			while (i < _sessions.Length && cached.Keys[i] == (PanelRank(_sessions[i], unseen), _sessions[i].LastEvent)) i++;
			if (i == _sessions.Length) return cached.Rows;
		}
		return BuildPanelOrder(unseen);
	}

	private IReadOnlyList<AgentSession> BuildPanelOrder(IReadOnlyCollection<string>? unseen)
	{
		var keys = new (int Rank, DateTimeOffset Time)[_sessions.Length];
		for (int i = 0; i < keys.Length; ++i)
			keys[i] = (PanelRank(_sessions[i], unseen), _sessions[i].LastEvent);
		var rows = Enumerable.Range(0, keys.Length).OrderBy(i => keys[i].Rank).ThenByDescending(i => keys[i].Time)
			.Select(i => _sessions[i]).ToList().AsReadOnly();
		_panelOrder = new PanelOrder(keys, rows);
		return rows;
	}

	public AgentSessionCollection ApplySignal(AgentSignal signal, DateTimeOffset now)
	{
		if (signal.SessionId.Length == 0) return this;
		AgentSession? previous = null;
		int previousIndex = -1;
		for (int i = 0; i < _sessions.Length; i++)
		{
			if (_sessions[i].Agent == signal.Agent && _sessions[i].SessionId == signal.SessionId)
			{
				previous = _sessions[i];
				previousIndex = i;
				break;
			}
		}
		if (signal.Kind == AgentSignalKind.End)
		{
			if (previousIndex < 0) return this;
			var remaining = new AgentSession[_sessions.Length - 1];
			Array.Copy(_sessions, 0, remaining, 0, previousIndex);
			Array.Copy(_sessions, previousIndex + 1, remaining, previousIndex, _sessions.Length - previousIndex - 1);
			return new AgentSessionCollection(remaining);
		}

		var state = signal.Kind switch
		{
			AgentSignalKind.Start or AgentSignalKind.Idle => AgentState.Listening,
			AgentSignalKind.Prompt or AgentSignalKind.Tool => AgentState.Working,
			AgentSignalKind.Waiting => AgentState.Waiting,
			AgentSignalKind.Done => AgentState.Done,
			_ => AgentState.Error
		};
		var sameState = previous?.State == state ? previous : null;
		var next = new AgentSession(signal.Agent, signal.SessionId,
			signal.Folder.Length > 0 ? signal.Folder : previous?.Folder ?? "",
			state, signal.Detail.Length > 0 ? signal.Detail : sameState?.Detail ?? "",
			sameState?.Since ?? now, now, signal.Pid ?? previous?.Pid,
			signal.Transcript.Length > 0 ? signal.Transcript : previous?.Transcript ?? "",
			signal.Label.Length > 0 ? signal.Label : previous?.Label ?? "");
		var latest = new AgentSession[Math.Min(MaxSessions + 1, _sessions.Length + (previousIndex < 0 ? 1 : 0))];
		int count = 0;
		for (int i = 0; i < _sessions.Length; i++)
		{
			if (i != previousIndex)
			{
				latest[count++] = _sessions[i];
			}
		}
		latest[count++] = next;
		for (int i = 1; i < count; i++)
		{
			AgentSession value = latest[i];
			int j = i;
			while (j > 0 && value.LastEvent > latest[j - 1].LastEvent)
			{
				latest[j] = latest[j - 1];
				j--;
			}
			latest[j] = value;
		}
		if (count <= MaxSessions)
		{
			return new AgentSessionCollection(latest);
		}
		var trimmed = new AgentSession[MaxSessions];
		Array.Copy(latest, trimmed, MaxSessions);
		return new AgentSessionCollection(trimmed);
	}

	public AgentSessionCollection ExpireStale(DateTimeOffset now)
	{
		List<AgentSession>? updated = null;
		for (int i = 0; i < Sessions.Count; i++)
		{
			var session = Sessions[i];
			var next = session.State switch
			{
				_ when now - session.LastEvent > SessionMaxAge => null,
				AgentState.Done when now - session.Since >= DoneResetDelay =>
					session with { State = AgentState.Listening, Since = now, Detail = "" },
				AgentState.Working when now - session.LastEvent >= WorkingStaleTimeout =>
					session with { State = AgentState.Unknown, Since = now },
				_ => session
			};
			// Keep the previous snapshot and avoid allocations on ordinary render ticks.
			if (updated == null && ReferenceEquals(next, session)) continue;
			updated ??= Sessions.Take(i).ToList();
			if (next != null) updated.Add(next);
		}
		return updated == null ? this : new AgentSessionCollection(updated.ToArray());
	}

	public AgentSessionCollection EndExitedProcesses(Func<int, bool> hasExited)
	{
		Dictionary<int, bool>? exits = null;
		List<AgentSession>? remaining = null;
		for (int i = 0; i < Sessions.Count; i++)
		{
			var session = Sessions[i];
			if (session.Pid is int pid)
			{
				exits ??= new Dictionary<int, bool>();
				if (!exits.TryGetValue(pid, out bool exited))
				{
					exited = hasExited(pid);
					exits[pid] = exited;
				}
				if (exited)
				{
					remaining ??= Sessions.Take(i).ToList();
					continue;
				}
			}
			remaining?.Add(session);
		}
		return remaining == null ? this : new AgentSessionCollection(remaining.ToArray());
	}

	public AgentSessionCollection GetActiveSessions() => new(Sessions
		.Where(session => session.State is AgentState.Working or AgentState.Waiting).ToArray());
}
