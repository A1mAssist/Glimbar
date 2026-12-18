using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AgentSessionTests
{
	[Fact]
	public void EndExitedProcessesRemovesEverySessionForDeadPidOnce()
	{
		var board = Board(
			("first", 42, AgentSignalKind.Prompt),
			("second", 42, AgentSignalKind.Waiting),
			("live", 99, AgentSignalKind.Prompt));
		var checks = new Dictionary<int, int>();

		var result = board.EndExitedProcesses(pid =>
		{
			checks[pid] = checks.GetValueOrDefault(pid) + 1;
			return pid == 42;
		});

		Assert.NotSame(board, result);
		Assert.Equal(["live"], result.Sessions.Select(session => session.SessionId));
		Assert.Equal(1, checks[42]);
		Assert.Equal(1, checks[99]);
	}

	[Fact]
	public void EndExitedProcessesKeepsAliveAndUntrackedSessions()
	{
		var board = Board(
			("untracked", null, AgentSignalKind.Prompt),
			("live", 7, AgentSignalKind.Waiting));
		var checks = new List<int>();

		var result = board.EndExitedProcesses(pid =>
		{
			checks.Add(pid);
			return false;
		});

		Assert.Same(board, result);
		Assert.Equal([7], checks);
		Assert.Equal(2, result.Sessions.Count);
	}

	[Fact]
	public void EndExitedProcessesCanRemoveTheLastSessions()
	{
		var board = Board(
			("one", 5, AgentSignalKind.Prompt),
			("two", 6, AgentSignalKind.Prompt));

		var result = board.EndExitedProcesses(_ => true);

		Assert.Empty(result.Sessions);
		Assert.Null(result.Lead);
	}

	private static AgentSessionCollection Board(params (string SessionId, int? Pid, AgentSignalKind Kind)[] signals)
	{
		var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
		AgentSessionCollection board = AgentSessionCollection.Empty;
		for (int i = 0; i < signals.Length; i++)
		{
			var (sessionId, pid, kind) = signals[i];
			board = board.ApplySignal(new AgentSignal(AgentKind.Codex, sessionId, @"C:\work", kind, pid: pid), now.AddSeconds(i));
		}
		return board;
	}
}
