using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private AgentsPanelState GetAgentsPanelState()
	{
		var panel = _demo.Mode == "agents" ? CreateDemoAgentsPanelState()
			: _settings.AgentsEnabled ? CreateLiveAgentsPanelState()
			: AgentsPanelState.Empty;
		panel.Scroll = _agentPanelScroll;
		return panel;
	}

	private bool HasNonIdleAgentSession() => _settings.AgentsEnabled && IsAgentPillActive(_agentSessions);

	// The pill follows the lead session. The list also accounts for unread completions.
	internal static bool IsAgentPillActive(AgentSessionCollection sessions) =>
		sessions.Lead?.State is AgentState.Working or AgentState.Waiting or AgentState.Error or AgentState.Unknown;

	private void HandleAgentHook(AgentKind agentKind, string payload, int? processId, string? eventName = null)
	{
		var signal = _settings.AgentsEnabled ? AgentHookParser.ParseHook(agentKind, payload, processId, eventName) : null;
		if (signal?.Agent == AgentKind.Codex && AgentMemoryPath.IsWithinMemoriesPath(signal.Folder, AgentHookConfigurator.GetCodexHomeDirectory()))
		{
			if (Interlocked.Exchange(ref _loggedAgentMemoryExclusion, 1) == 0)
				AppLogger.Log("Agents: Codex's own memory work is left off the island");
			return;
		}

		if (signal != null)
			CacheAgentProcessStartTime(signal.Pid);
		if (TraceAgentEvents)
		{
			string report = signal == null ? "ignored" : $"{signal.Kind} {signal.Detail}";
			AppLogger.Log($"Agent report ({agentKind}, pid {processId?.ToString() ?? "?"}): {report}, " +
				$"{payload.Length} bytes, on={_settings.AgentsEnabled}, starts {payload[..Math.Min(40, payload.Length)]}");
		}
		if (signal != null)
		{
			_pendingAgentSignals.Enqueue(signal);
			InvalidateIsland();
		}
	}

	private void HandleNamedAgentHook(string agentName, string payload, IReadOnlyDictionary<string, string> metadata, int? processId)
	{
		string? name = _settings.AgentsEnabled ? AgentNotifier.FindName(_settings.CustomAgents, agentName) : null;
		if (name == null)
		{
			if (TraceAgentEvents)
				AppLogger.Log($"Custom agent report from \"{agentName}\" ignored: not on the list, or agents are off");
			return;
		}

		var signal = AgentHookParser.ParseCustomSignal(name, payload, metadata, processId);
		if (TraceAgentEvents)
		{
			string report = signal == null ? "ignored" : $"{signal.Kind} {signal.Detail}";
			AppLogger.Log($"Custom agent report ({name}): {report}");
		}
		if (signal != null)
		{
			CacheAgentProcessStartTime(signal.Pid);
			_pendingAgentSignals.Enqueue(signal);
			InvalidateIsland();
		}
	}

	private void TickAgentSessions(double nowSeconds)
	{
		if (!_settings.AgentsEnabled)
		{
			// ConcurrentQueue.Clear replaces its segment even when no signal arrived.
			if (!_pendingAgentSignals.IsEmpty) _pendingAgentSignals.Clear();
			if (_unseenAgentSessionIds.Count > 0) _unseenAgentSessionIds.Clear();
			if (_agentSessions.Sessions.Count > 0)
				_agentSessions = AgentSessionCollection.Empty;
			ResetActiveAgentSessionState();
			return;
		}

		var now = DateTimeOffset.Now;
		var previous = _agentSessions;
		while (_pendingAgentSignals.TryDequeue(out var signal))
			_agentSessions = _agentSessions.ApplySignal(signal, now);
		if (nowSeconds >= _nextAgentExpiryAt)
		{
			_nextAgentExpiryAt = nowSeconds + 1;
			_agentSessions = _agentSessions.ExpireStale(now);
		}

		// Notify only for the final state of this frame, after draining all pending signals.
		if (previous != _agentSessions)
			ApplyAgentSessionChanges(previous, _agentSessions, _activeAgentKey, _unseenAgentSessionIds,
				_settings.AgentsNotifyDone, ShowAgentSessionNotification);
		ReconcileActiveAgentSession(nowSeconds);
		RefreshAgentTranscriptTitles(nowSeconds);
		RefreshCodexTranscriptCompletion(nowSeconds);
	}

	internal static void ApplyAgentSessionChanges(AgentSessionCollection previous, AgentSessionCollection current,
		(AgentKind Agent, string SessionId)? activeKey, HashSet<string> unseen, bool notifyDone, Action<AgentSession> notify)
	{
		unseen.RemoveWhere(key => !current.Sessions.Any(session => session.Key == key));
		foreach (var session in current.Sessions)
		{
			var key = (session.Agent, session.SessionId);
			var previousState = FindAgentSession(previous, key)?.State;
			if (previousState == session.State)
				continue;

			switch (session.State)
			{
				case AgentState.Done:
					// An unread completion and a completion popup have different requirements.
					if (previousState != AgentState.Listening && activeKey != key)
						unseen.Add(session.Key);
					if (notifyDone && previousState == AgentState.Working)
						notify(session);
					break;
				case AgentState.Waiting or AgentState.Error:
					unseen.Remove(session.Key);
					notify(session);
					break;
				case AgentState.Working:
					unseen.Remove(session.Key);
					break;
			}
		}
	}

	private void ShowAgentSessionNotification(AgentSession session)
	{
		var notice = GetAgentNotificationContent(session, _islandMetrics.NotificationSeconds);
		Action? onClick = session.Pid is not null || session.Agent != AgentKind.Custom
			? () => AgentWindowActivator.TryActivateAppWindow(session.Pid, session.Agent)
			: null;
		ShowNotification(notice.Title, notice.Body, onClick, notice.Seconds, notice.Glyph);
	}

	internal static (string Title, string Body, float Seconds, NoticeGlyph Glyph) GetAgentNotificationContent(
		AgentSession session, float notificationSeconds)
	{
		string name = IslandRenderer.GetAgentDisplayName(session);
		NoticeGlyph agentGlyph = session.Agent switch
		{
			AgentKind.Claude => NoticeGlyph.AgentClaude,
			AgentKind.Codex => NoticeGlyph.AgentCodex,
			AgentKind.Antigravity => NoticeGlyph.AgentAntigravity,
			AgentKind.OhMyPi => NoticeGlyph.AgentOhMyPi,
			AgentKind.Pi => NoticeGlyph.AgentPi,
			AgentKind.Kiki => NoticeGlyph.AgentKiki,
			AgentKind.Gemini => NoticeGlyph.AgentGemini,
			AgentKind.Copilot => NoticeGlyph.AgentCopilot,
			AgentKind.QwenCode => NoticeGlyph.AgentQwenCode,
			AgentKind.KimiCode => NoticeGlyph.AgentKimiCode,
			AgentKind.DeepSeekHarness => NoticeGlyph.AgentDeepSeekHarness,
			AgentKind.OpenCode => NoticeGlyph.AgentOpenCode,
			AgentKind.ZCode => NoticeGlyph.AgentZCode,
			_ => NoticeGlyph.Script,
		};
		string project = session.Project;
		if (project.Length == 0)
			project = name;
		if (session.State == AgentState.Done)
			return (GlimbarLocalization.TranslateFormat("{0} finished", name), project, 0f, agentGlyph);

		string body = session.Detail.Length == 0 ? project : $"{project} · {session.Detail}";
		return session.State switch
		{
			AgentState.Waiting => (GlimbarLocalization.TranslateFormat("{0} needs you", name), body,
				notificationSeconds + 3f, agentGlyph),
			AgentState.Error => (GlimbarLocalization.TranslateFormat("{0} stopped", name), body, 0f, NoticeGlyph.Warning),
			_ => throw new ArgumentOutOfRangeException(nameof(session), session.State, "Unexpected notification state")
		};
	}

	private void HandleAgentPanelHit(IslandWindow window, Hit hit)
	{
		if (_demo.Mode == "agents")
			return;

		switch (hit.Kind)
		{
			case IslandHit.AgentPill:
				if (_agentSessions.Lead is { } lead)
					SetActiveAgentSession(lead);
				window.PanelController.SelectPanel(CardPanel.Agents);
				window.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "a click on the agents' pill");
				break;
			case IslandHit.AgentRow:
				var rows = _agentsPanelState.Ordered;
				if ((uint)hit.Index < (uint)rows.Count)
					SetActiveAgentSession(rows[hit.Index]);
				break;
			case IslandHit.AgentBack:
				ResetActiveAgentSessionState();
				break;
			case IslandHit.AgentReply:
				PromptForAgentReply();
				break;
			case IslandHit.AgentStop:
				StopActiveAgentSession();
				break;
			case IslandHit.AgentNew:
				EndActiveAgentSession();
				break;
			case IslandHit.AgentTerminal:
				if (_activeAgentSession is { } active && !AgentWindowActivator.TryActivateAppWindow(active.Pid, active.Agent))
					ShowNotification(GlimbarLocalization.Translate("Could not find its window"),
						GlimbarLocalization.Translate("The app or terminal may not be open."), glyph: NoticeGlyph.Script);
				break;
			case IslandHit.AgentsClear:
				_agentSessions = _agentSessions.GetActiveSessions();
				_unseenAgentSessionIds.Clear();
				break;
		}
	}

	private AgentsPanelState CreateDemoAgentsPanelState()
	{
		var now = DateTimeOffset.Now;
		_demoAgentSessions ??= AgentSessionCollection.Empty
			.ApplySignal(new AgentSignal(AgentKind.Antigravity, "d", @"C:\code\docs", AgentSignalKind.Start,
				transcript: "demo-4"), now.AddMinutes(-26))
			.ApplySignal(new AgentSignal(AgentKind.Claude, "c", @"C:\code\api", AgentSignalKind.Done,
				transcript: "demo-3"), now.AddSeconds(-3))
			.ApplySignal(new AgentSignal(AgentKind.Codex, "b", @"C:\code\storefront", AgentSignalKind.Waiting,
				"Allow Bash?", transcript: "demo-2"), now.AddSeconds(-48))
			.ApplySignal(new AgentSignal(AgentKind.Claude, "a", @"C:\code\glimbar", AgentSignalKind.Tool,
				"Editing IslandRenderer.Agents.cs", transcript: "demo-1"), now.AddMinutes(-4).AddSeconds(-12));

		var panel = new AgentsPanelState(_demoAgentSessions, now, true, Names: DemoAgentTitles, Unseen: ["Claude:c"]);
		if (!OpenDemoAgent)
			return panel;

		panel.Open = _demoAgentSessions.Sessions.First(session => session.SessionId == "a");
		panel.Summary = new AgentSummary(
			"Redesign the agents tab",
			"Make the agents tab easy to read at a glance",
			"Each session is a card now: the agent's mark with a ring that moves while it works, and what it is doing as an icon. Next, the steps beside the reply.",
			new AgentActivityMetrics(["IslandRenderer.Agents.cs", "AgentTool.cs"], 3, 9, 2, 0, 1),
			steps: [
				new AgentStep(AgentToolKind.Reading, "IslandRenderer.Agents.cs"),
				new AgentStep(AgentToolKind.Searching, "DrawAgentRow"),
				new AgentStep(AgentToolKind.Planning, ""),
				new AgentStep(AgentToolKind.Command, "Run the tests"),
				new AgentStep(AgentToolKind.Editing, "AgentTool.cs"),
				new AgentStep(AgentToolKind.Editing, "IslandRenderer.Agents.cs")
			], todoDone: 3, todoTotal: 5);
		panel.CanType = true;
		return panel;
	}
}
