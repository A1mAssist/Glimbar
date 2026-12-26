using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Agents;

internal sealed class AgentsCoordinator : IDisposable
{
	private static readonly bool TraceAgentEvents = Environment.GetEnvironmentVariable("GLIMBAR_AGENT_DEBUG") == "1";
	private static readonly bool OpenDemoAgent = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_AGENT_OPEN") == "1";
	private static readonly Dictionary<string, string> DemoAgentTitles = new Dictionary<string, string>
	{
		["demo-1"] = "Redesign the agents tab",
		["demo-2"] = "Fix tax rounding at checkout",
		["demo-3"] = "Rate limits for the public API",
		["demo-4"] = "Write the release notes"
	};

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly DemoCoordinator _demo;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IslandMetrics _islandMetrics;
	private readonly Action<Action> _post;
	private readonly NotificationCoordinator _notifications;
	private readonly TextEditorService _textEditor;
	private DisplayCoordinator _display = null!;
	private readonly AgentTranscriptTracker _transcripts;
	private NotifyEndpointServer? _endpoint;
	private bool _wired;

	private (AgentKind Agent, string SessionId)? _activeAgentKey;
	private AgentSession? _activeAgentSession;
	private bool _agentProcessTracked;
	private int? _lastAgentProcessId;
	private double _lastAgentStateAt;
	private AgentState _lastAgentState;
	private volatile object? _agentCanType;
	private string _agentHostApp = "";
	private readonly ConcurrentDictionary<int, DateTime> _agentProcessStartTimes = new ConcurrentDictionary<int, DateTime>();
	private readonly ConcurrentQueue<AgentSignal> _pendingAgentSignals = new ConcurrentQueue<AgentSignal>();
	private AgentSessionCollection _agentSessions = AgentSessionCollection.Empty;
	private readonly HashSet<string> _unseenAgentSessionIds = new HashSet<string>();
	private IReadOnlyCollection<string> _unseenSnapshot = [];
	private AgentsPanelState _agentsPanelState = AgentsPanelState.Empty;
	private double _nextAgentExpiryAt;
	private int _agentPanelScroll;
	private int _loggedAgentMemoryExclusion;
	private AgentSessionCollection? _demoAgentSessions;

	internal AgentsCoordinator(
		RuntimeSettingsStore settingsStore,
		DemoCoordinator demo,
		Stopwatch uptimeStopwatch,
		IslandMetrics islandMetrics,
		Action<Action> post,
		NotificationCoordinator notifications,
		TextEditorService textEditor)
	{
		_settingsStore = settingsStore;
		_demo = demo;
		_uptimeStopwatch = uptimeStopwatch;
		_islandMetrics = islandMetrics;
		_post = post;
		_notifications = notifications;
		_textEditor = textEditor;
		_transcripts = new AgentTranscriptTracker(
			() => _activeAgentSession,
			() => _agentSessions,
			post,
			InvalidateIsland,
			EnqueueSignal);
	}

	internal void AttachCollaborators(DisplayCoordinator display) => _display = display;

	private void InvalidateIsland() => _display.InvalidateIsland();

	internal AgentsPanelState GetPanelState()
	{
		var panel = _demo.Mode == "agents" ? CreateDemoAgentsPanelState()
			: _settingsStore.Current.AgentsEnabled ? CreateLiveAgentsPanelState()
			: AgentsPanelState.Empty;
		panel.Scroll = _agentPanelScroll;
		return panel;
	}

	internal bool HasNonIdleAgentSession() => _settingsStore.Current.AgentsEnabled && IsAgentPillActive(_agentSessions);

	internal float MeasurePillWidth(IslandRenderer renderer) => AgentsPainter.MeasurePillWidth(renderer, _agentSessions, DateTimeOffset.Now);

	// The pill follows the lead session. The list also accounts for unread completions.
	internal static bool IsAgentPillActive(AgentSessionCollection sessions) =>
		sessions.Lead?.State is AgentState.Working or AgentState.Waiting or AgentState.Error or AgentState.Unknown;

	internal void Tick(double nowSeconds)
	{
		if (!_settingsStore.Current.AgentsEnabled)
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
			_agentSessions = _agentSessions.EndExitedProcesses(IsAgentProcessGone);
			_agentSessions = _agentSessions.ExpireStale(now);
		}

		// Notify only for the final state of this frame, after draining all pending signals.
		if (previous != _agentSessions)
			ApplyAgentSessionChanges(previous, _agentSessions, _activeAgentKey, _unseenAgentSessionIds,
				_settingsStore.Current.AgentsNotifyDone, ShowAgentSessionNotification);
		ReconcileActiveAgentSession(nowSeconds);
		PruneAgentProcessStartTimes();
		_transcripts.RefreshTitles(nowSeconds);
		_transcripts.RefreshCodexCompletion(nowSeconds);
	}

	internal void Wire(NotifyEndpointServer endpoint)
	{
		if (_wired)
			return;
		_wired = true;
		_endpoint = endpoint;
		endpoint.AgentHookReceived += HandleAgentHook;
		endpoint.CustomAgentHookReceived += HandleNamedAgentHook;
		endpoint.IsCustomAgentConfigured = agentName => AgentNotifier.FindName(_settingsStore.Current.CustomAgents, agentName) != null;
	}

	internal void HandlePanelHit(IslandWindow window, Hit hit)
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
					_notifications.Show(GlimbarLocalization.Translate("Could not find its window"),
						GlimbarLocalization.Translate("The app or terminal may not be open."), null, 0f, NoticeGlyph.Script);
				break;
			case IslandHit.AgentsClear:
				_agentSessions = _agentSessions.GetActiveSessions();
				_unseenAgentSessionIds.Clear();
				break;
		}
	}

	internal void ScrollPanel(int direction, int maxScroll)
	{
		_agentPanelScroll = Math.Clamp(_agentPanelScroll + direction, 0, maxScroll);
	}

	public void Dispose()
	{
		if (_endpoint is not { } endpoint)
			return;
		_endpoint = null;
		endpoint.AgentHookReceived -= HandleAgentHook;
		endpoint.CustomAgentHookReceived -= HandleNamedAgentHook;
		if (endpoint.IsCustomAgentConfigured is not null)
			endpoint.IsCustomAgentConfigured = null;
	}

	private void HandleAgentHook(AgentKind agentKind, string payload, int? processId, string? eventName = null)
	{
		var signal = _settingsStore.Current.AgentsEnabled ? AgentHookParser.ParseHook(agentKind, payload, processId, eventName) : null;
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
				$"{payload.Length} bytes, on={_settingsStore.Current.AgentsEnabled}, starts {payload[..Math.Min(40, payload.Length)]}");
		}
		if (signal != null)
			EnqueueSignal(signal);
	}

	private void HandleNamedAgentHook(string agentName, string payload, IReadOnlyDictionary<string, string> metadata, int? processId)
	{
		string? name = _settingsStore.Current.AgentsEnabled ? AgentNotifier.FindName(_settingsStore.Current.CustomAgents, agentName) : null;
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
			EnqueueSignal(signal);
		}
	}

	private void EnqueueSignal(AgentSignal signal)
	{
		_pendingAgentSignals.Enqueue(signal);
		_display.InvalidateIsland();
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

	internal event Action<double>? TaskCompleted;

	private void ShowAgentSessionNotification(AgentSession session)
	{
		if (session.State == AgentState.Done) TaskCompleted?.Invoke(_uptimeStopwatch.Elapsed.TotalSeconds);
		var notice = GetAgentNotificationContent(session, _islandMetrics.NotificationSeconds);
		Action? onClick = session.Pid is not null || session.Agent != AgentKind.Custom
			? () => AgentWindowActivator.TryActivateAppWindow(session.Pid, session.Agent)
			: null;
		_notifications.Show(notice.Title, notice.Body, onClick, notice.Seconds, notice.Glyph);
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

	internal static IReadOnlyCollection<string> SnapshotUnseen(HashSet<string> current, IReadOnlyCollection<string> previous)
	{
		if (current.Count == 0) return Array.Empty<string>();
		if (current.Count == previous.Count && previous is string[] keys)
		{
			int i = 0;
			while (i < keys.Length && current.Contains(keys[i])) ++i;
			if (i == keys.Length) return previous;
		}
		return current.ToArray();
	}

	private AgentsPanelState CreateLiveAgentsPanelState()
	{
		_unseenSnapshot = SnapshotUnseen(_unseenAgentSessionIds, _unseenSnapshot);
		var panel = new AgentsPanelState(_agentSessions, DateTimeOffset.Now, AgentHookConfigurator.HasAnyConfiguredHooks(),
			Names: _transcripts.Titles, Unseen: _unseenSnapshot);

		// Keep the row order from the displayed frame for subsequent clicks.
		_agentsPanelState = panel;
		if (_activeAgentSession is { } session)
		{
			panel.Open = session;
			panel.Summary = _transcripts.ActiveSummary;
			panel.CanType = _agentCanType as bool?;
			panel.HostApp = _agentHostApp;
		}
		return panel;
	}

	private void CacheAgentProcessStartTime(int? processId)
	{
		if (processId is not int pid || TryGetProcessStartTime(pid) is not { } startedAt)
			return;
		if (_agentProcessStartTimes.TryGetValue(pid, out var previousStart) && previousStart != startedAt)
		{
			// Windows reused the PID: close the old process's sessions before the new signal arrives.
			foreach (AgentSession session in Volatile.Read(ref _agentSessions).Sessions)
			{
				if (session.Pid == pid)
					EnqueueSignal(new AgentSignal(session.Agent, session.SessionId, session.Folder, AgentSignalKind.End));
			}
		}
		if (!_agentProcessStartTimes.TryGetValue(pid, out var cachedStart) || cachedStart != startedAt)
			_agentProcessStartTimes[pid] = startedAt;
	}

	private bool IsAgentProcessGone(int processId) =>
		_agentProcessStartTimes.TryGetValue(processId, out var startedAt) && TryGetProcessStartTime(processId) != startedAt;

	private void PruneAgentProcessStartTimes()
	{
		if (_agentProcessStartTimes.IsEmpty)
			return;
		foreach (var (pid, startedAt) in _agentProcessStartTimes)
		{
			if (_activeAgentSession?.Pid == pid)
				continue;
			bool referenced = false;
			foreach (AgentSession session in _agentSessions.Sessions)
			{
				if (session.Pid == pid)
				{
					referenced = true;
					break;
				}
			}
			// Keep live entries: a hook may have cached its PID just before its signal is enqueued.
			if (!referenced && TryGetProcessStartTime(pid) != startedAt)
				_agentProcessStartTimes.TryRemove(pid, out _);
		}
	}

	private bool IsSameTrackedProcessInstance(int processId) =>
		_agentProcessStartTimes.TryGetValue(processId, out var startedAt) && TryGetProcessStartTime(processId) == startedAt;

	private static DateTime? TryGetProcessStartTime(int processId)
	{
		try
		{
			using var process = Process.GetProcessById(processId);
			return process.StartTime;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			return null;
		}
	}

	private void SetActiveAgentSession(AgentSession session)
	{
		_unseenAgentSessionIds.Remove(session.Key);
		ResetActiveAgentSessionState();
		_activeAgentKey = (session.Agent, session.SessionId);
		_activeAgentSession = session;
		ReconcileActiveAgentSession(_uptimeStopwatch.Elapsed.TotalSeconds);
	}

	private void ResetActiveAgentSessionState()
	{
		_activeAgentKey = null;
		_activeAgentSession = null;
		_agentProcessTracked = false;
		_transcripts.ResetPreview();
		_lastAgentProcessId = null;
		_agentCanType = null;
		_agentHostApp = "";
	}

	internal static AgentSession? FindAgentSession(AgentSessionCollection board,
		(AgentKind Agent, string SessionId) key, int? previousPid = null)
	{
		var exact = board.Sessions.FirstOrDefault(session => session.Agent == key.Agent && session.SessionId == key.SessionId);
		if (exact != null || previousPid == null)
			return exact;

		// Only the open detail view follows a new session in the same process.
		return board.Sessions.FirstOrDefault(session => session.Agent == key.Agent && session.Pid == previousPid);
	}

	private void ReconcileActiveAgentSession(double nowSeconds)
	{
		if (_activeAgentKey is not { } key)
			return;

		var session = FindAgentSession(_agentSessions, key, _activeAgentSession?.Pid);
		if (session != null)
		{
			if (session.SessionId != key.SessionId)
			{
				_activeAgentKey = (session.Agent, session.SessionId);
				_transcripts.ResetSessionPreview();
			}
			_activeAgentSession = session;
			_agentProcessTracked = false;
		}
		else if (_activeAgentSession is { Pid: int openPid } open && !IsAgentProcessGone(openPid))
		{
			// Keep a listening placeholder until this process reports its next session.
			if (!_agentProcessTracked)
			{
				_agentProcessTracked = true;
				_activeAgentSession = open with
				{
					State = AgentState.Listening,
					Detail = "",
					Transcript = "",
					Since = DateTimeOffset.Now
				};
				_transcripts.EnterListeningPlaceholder();
				_lastAgentProcessId = null;
			}
		}
		else
		{
			ResetActiveAgentSessionState();
			return;
		}

		if (_activeAgentSession.Pid is int pid && ShouldRefreshAgentInputStatus(pid, _activeAgentSession.State, nowSeconds))
			RefreshAgentInputStatus(pid, _activeAgentSession.Agent, _activeAgentSession.State, nowSeconds);
		_transcripts.RefreshPreview(nowSeconds);
	}

	private bool ShouldRefreshAgentInputStatus(int processId, AgentState state, double nowSeconds)
	{
		double elapsed = nowSeconds - _lastAgentStateAt;
		return processId != _lastAgentProcessId ||
			(state != _lastAgentState && elapsed > 2) ||
			(_agentCanType is false && elapsed > 10);
	}

	private void RefreshAgentInputStatus(int processId, AgentKind agentKind, AgentState state, double nowSeconds)
	{
		bool processChanged = processId != _lastAgentProcessId;
		_lastAgentProcessId = processId;
		_lastAgentStateAt = nowSeconds;
		_lastAgentState = state;
		if (processChanged)
		{
			_agentCanType = null;
			_agentHostApp = "";
		}
		Task.Run(async () =>
		{
			bool canType = IsSameTrackedProcessInstance(processId) &&
				await ConsoleInputInjector.CheckConsoleInputAsync(processId).ConfigureAwait(false);
			string hostApp = canType ? "" : AgentWindowActivator.GetAppDisplayName(processId, agentKind);
			_post(() =>
			{
				if (_lastAgentProcessId == processId)
				{
					_agentCanType = canType;
					_agentHostApp = hostApp;
				}
			});
		});
	}

	private bool HasWaitingSession(AgentKind agentKind, int processId) =>
		IsAgentWaitingForInput(Volatile.Read(in _agentSessions), agentKind, processId);

	internal static bool IsAgentWaitingForInput(AgentSessionCollection board, AgentKind agentKind, int processId) =>
		board.Sessions.Any(session => session.Agent == agentKind && session.Pid == processId && session.State == AgentState.Waiting);

	private bool NotifyWaitingSession(AgentKind agentKind, int processId)
	{
		if (!HasWaitingSession(agentKind, processId))
			return false;

		_notifications.Show(GlimbarLocalization.TranslateFormat("{0} is asking something", IslandRenderer.GetAgentKindName(agentKind)),
			GlimbarLocalization.Translate("Answer it in its terminal; nothing was typed."), null, 0f, NoticeGlyph.Script);
		return true;
	}

	private void PromptForAgentReply()
	{
		if (_activeAgentSession is not { Pid: int pid } session || NotifyWaitingSession(session.Agent, pid))
			return;

		string description = GetAgentReplyPreview(_transcripts.ActiveSummary?.Reply);
		_textEditor.ShowTextInputDialog(_settingsStore.Current, IslandRenderer.GetAgentDisplayName(session), description, reply =>
			_post(() =>
			{
				// The original session may have started asking a question while the dialog was open.
				if (!NotifyWaitingSession(session.Agent, pid))
					InjectAgentKeySteps(session.Agent, pid, AgentCommandCatalog.BuildTypeTextSteps(reply));
			}));
	}

	internal static string GetAgentReplyPreview(string? reply)
	{
		const int maxLength = 160;
		if (reply == null || reply.Length <= maxLength)
			return reply ?? "";

		int cut = maxLength - 1;
		if (char.IsHighSurrogate(reply[cut - 1]))
			cut--;
		return reply[..cut] + "…";
	}

	private void StopActiveAgentSession()
	{
		if (_activeAgentSession is not { Pid: int pid } session)
			return;

		InjectAgentKeySteps(session.Agent, pid, AgentCommandCatalog.BuildEscapeSteps(session.Agent), force: true,
			typed: () => ApplyAgentCommandResult(session, AgentSignalKind.Idle));
	}

	private void EndActiveAgentSession()
	{
		if (_activeAgentSession is not { Pid: int pid } session || NotifyWaitingSession(session.Agent, pid))
			return;

		bool interrupt = session.State is AgentState.Working or AgentState.Unknown;
		InjectAgentKeySteps(session.Agent, pid, AgentCommandCatalog.BuildLaunchSteps(session.Agent, interrupt),
			typed: () => ApplyAgentCommandResult(session, AgentSignalKind.End));
	}

	private void ApplyAgentCommandResult(AgentSession session, AgentSignalKind result)
	{
		var signal = new AgentSignal(session.Agent, session.SessionId, session.Folder, result);
		_agentSessions = _agentSessions.ApplySignal(signal, DateTimeOffset.Now);
	}

	private void InjectAgentKeySteps(AgentKind agentKind, int processId, IReadOnlyList<KeyStep> keySteps, bool force = false, Action? typed = null)
	{
		if (keySteps.Count == 0)
		{
			return;
		}
		Task.Run(async () =>
		{
			if (await ConsoleInputInjector.SendKeyStepsAsync(processId, keySteps,
				() => IsSameTrackedProcessInstance(processId) && (force || !HasWaitingSession(agentKind, processId))).ConfigureAwait(false))
			{
				if (typed != null)
				{
					_post(typed);
				}
			}
			else
			{
				_post(() =>
				{
					if (_lastAgentProcessId == processId && !IsSameTrackedProcessInstance(processId))
						_agentCanType = false;
					_notifications.Show(GlimbarLocalization.Translate("Could not type into its terminal"),
						GlimbarLocalization.Translate("It may have closed, started asking something, or left its prompt."),
						null, 0f, NoticeGlyph.Warning);
				});
			}
		});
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
