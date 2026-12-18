using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private IReadOnlyCollection<string> _unseenSnapshot = [];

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
			Names: _agentTitles, Unseen: _unseenSnapshot);

		// Keep the row order from the displayed frame for subsequent clicks.
		_agentSessionsSnapshot = panel.Board;
		_agentsPanelState = panel;
		if (_activeAgentSession is { } session)
		{
			panel.Open = session;
			panel.Summary = _activeAgentSummary;
			panel.CanType = _agentCanType as bool?;
			panel.HostApp = _agentHostApp;
		}
		return panel;
	}

	private void CacheAgentProcessStartTime(int? processId)
	{
		if (processId is int pid && !_agentProcessStartTimes.ContainsKey(pid) && TryGetProcessStartTime(pid) is { } startedAt)
			_agentProcessStartTimes[pid] = startedAt;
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
		_activeAgentSummary = null;
		_lastTranscriptPath = "";
		_lastTranscriptLength = -1;
		_lastTranscriptWriteTicks = 0;
		_lastTranscriptCheckAt = 0;
		_transcriptReader = null;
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
				_activeAgentSummary = null;
				_lastTranscriptPath = "";
				_lastTranscriptLength = -1;
				_lastTranscriptWriteTicks = 0;
			}
			_activeAgentSession = session;
			_agentProcessTracked = false;
		}
		else if (_activeAgentSession is { Pid: not null } open)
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
				_activeAgentSummary = AgentSummary.Empty;
				_transcriptReader = null;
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
		RefreshAgentTranscriptPreview(nowSeconds);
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
			PostToMainThread(() =>
			{
				if (_lastAgentProcessId == processId)
				{
					_agentCanType = canType;
					_agentHostApp = hostApp;
				}
			});
		});
	}

	private void RefreshAgentTranscriptPreview(double nowSeconds)
	{
		string? path = _activeAgentSession?.Transcript;
		if (string.IsNullOrEmpty(path) || _readingTranscript || nowSeconds - _lastTranscriptCheckAt < 1)
			return;

		_lastTranscriptCheckAt = nowSeconds;
		long length;
		long writeTicks;
		try
		{
			var file = new FileInfo(path);
			if (!file.Exists)
				return;
			length = file.Length;
			writeTicks = file.LastWriteTimeUtc.Ticks;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return;
		}
		if (path == _lastTranscriptPath && length == _lastTranscriptLength && writeTicks == _lastTranscriptWriteTicks)
			return;

		_readingTranscript = true;
		string observedPath = path;
		var cached = _transcriptReader;
		var reader = cached?.Path == path ? cached : new TextFilePreviewReader(path);
		Task.Run(() =>
		{
			try
			{
				var summary = reader.ReadSummary();
				PostToMainThread(() =>
				{
					if (_activeAgentSession?.Transcript != observedPath)
						return;
					_transcriptReader = reader;
					_activeAgentSummary = summary;
					_lastTranscriptPath = observedPath;
					_lastTranscriptLength = length;
					_lastTranscriptWriteTicks = writeTicks;
				});
			}
			catch (Exception exception)
			{
				AppLogger.Log("Agent transcript: " + exception.Message);
			}
			finally
			{
				_readingTranscript = false;
				InvalidateIsland();
			}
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

		ShowNotification(GlimbarLocalization.TranslateFormat("{0} is asking something", IslandRenderer.GetAgentKindName(agentKind)),
			GlimbarLocalization.Translate("Answer it in its terminal; nothing was typed."), glyph: NoticeGlyph.Script);
		return true;
	}

	private void PromptForAgentReply()
	{
		if (_activeAgentSession is not { Pid: int pid } session || NotifyWaitingSession(session.Agent, pid))
			return;

		string description = GetAgentReplyPreview(_activeAgentSummary?.Reply);
		WindowServices.TextEditor.ShowTextInputDialog(_settings, IslandRenderer.GetAgentDisplayName(session), description, reply =>
			PostToMainThread(() =>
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
					PostToMainThread(typed);
				}
			}
			else
			{
				PostToMainThread(() =>
				{
					if (_lastAgentProcessId == processId && !IsSameTrackedProcessInstance(processId))
						_agentCanType = false;
					ShowNotification(GlimbarLocalization.Translate("Could not type into its terminal"),
						GlimbarLocalization.Translate("It may have closed, started asking something, or left its prompt."),
						glyph: NoticeGlyph.Warning);
				});
			}
		});
	}
}
