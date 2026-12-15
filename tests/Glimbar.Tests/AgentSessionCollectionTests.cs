using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Rendering;

namespace Glimbar.Tests;

public sealed class AgentSessionCollectionTests
{
	private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

	private static AgentSignal Signal(string id, AgentSignalKind kind) => new(AgentKind.Custom, id, "", kind);

	[Fact]
	public void NewSignalsKeepIdentityButOnlyInheritDetailsWithinTheSameState()
	{
		var first = new AgentSignal(AgentKind.Custom, "01", "docs", AgentSignalKind.Prompt, "Review", 27, "notes", "Scout");
		var board = AgentSessionCollection.Empty.ApplySignal(first, Start);
		board = board.ApplySignal(Signal("01", AgentSignalKind.Tool), Start.AddSeconds(1));
		var working = Assert.Single(board.Sessions);
		Assert.Equal(("Review", Start, Start.AddSeconds(1)), (working.Detail, working.Since, working.LastEvent));
		var waiting = Assert.Single(board.ApplySignal(Signal("01", AgentSignalKind.Waiting), Start.AddSeconds(2)).Sessions);
		Assert.Equal(("", Start.AddSeconds(2)), (waiting.Detail, waiting.Since));
		Assert.Equal(("docs", 27, "notes", "Scout"), (waiting.Folder, waiting.Pid, waiting.Transcript, waiting.Label));
		Assert.Equal(AgentState.Working, working.State);
	}

	[Fact]
	public void DifferentAgentsMayUseTheSameId()
	{
		var board = AgentSessionCollection.Empty.ApplySignal(Signal("a", AgentSignalKind.Prompt), Start)
			.ApplySignal(Signal("a", AgentSignalKind.Waiting) with { Agent = AgentKind.Claude }, Start);
		Assert.True(board.HasWaitingSession());
		Assert.Equal(AgentKind.Claude, board.Lead?.Agent);
		Assert.Equal(2, board.GetActiveSessions().Sessions.Count);
		var remaining = board.ApplySignal(Signal("a", AgentSignalKind.End), Start);
		Assert.Equal(AgentKind.Claude, Assert.Single(remaining.Sessions).Agent);
		Assert.Same(remaining, remaining.ApplySignal(Signal("", AgentSignalKind.Tool), Start));
	}

	[Fact]
	public void ExpirationIsInclusiveForStatusAndExclusiveForRemoval()
	{
		var board = AgentSessionCollection.Empty.ApplySignal(Signal("working", AgentSignalKind.Tool), Start)
			.ApplySignal(Signal("done", AgentSignalKind.Done) with { Detail = "summary" }, Start);
		Assert.Same(board, board.ExpireStale(Start.AddSeconds(4).AddTicks(-1)));
		var reset = board.ExpireStale(Start.AddSeconds(4));
		var done = reset.Sessions.Single(session => session.SessionId == "done");
		Assert.Equal(AgentState.Listening, done.State);
		Assert.Empty(done.Detail);
		Assert.Same(reset, reset.ExpireStale(Start.AddMinutes(10).AddTicks(-1)));
		var stale = reset.ExpireStale(Start.AddMinutes(10));
		Assert.Equal(AgentState.Unknown, stale.Lead?.State);
		Assert.Same(stale, stale.ExpireStale(Start.AddHours(3)));
		Assert.Empty(stale.ExpireStale(Start.AddHours(3).AddTicks(1)).Sessions);
	}

	[Fact]
	public void NewestEightAreRetainedAndPanelRanksUnreadCompletionsAboveWork()
	{
		var board = AgentSessionCollection.Empty;
		for (int i = 0; i < 9; ++i)
			board = board.ApplySignal(Signal(i.ToString(), AgentSignalKind.Tool), Start.AddSeconds(i));
		Assert.Equal(8, board.Sessions.Count);
		Assert.DoesNotContain(board.Sessions, s => s.SessionId == "0");
		board = board.ApplySignal(Signal("1", AgentSignalKind.Done) with { Transcript = "notes" }, Start.AddSeconds(10))
			.ExpireStale(Start.AddSeconds(14));
		var completed = board.Sessions.Single(session => session.SessionId == "1");
		var panel = new AgentsPanelState(board, Start, true, Names: new Dictionary<string, string> { ["notes"] = "Planning" },
			Unseen: [completed.Key]);
		Assert.Equal("8", panel.Lead?.SessionId);
		Assert.Same(completed, panel.Ordered[0]);
		Assert.True(panel.IsUnseen(completed));
		Assert.Equal("Planning", panel.GetTitle(completed));
	}

	[Fact]
	public void LeadMatchesTheStableRankingForUrgencyAndEqualEventTimes()
	{
		var board = AgentSessionCollection.Empty
			.ApplySignal(Signal("first", AgentSignalKind.Tool), Start)
			.ApplySignal(Signal("second", AgentSignalKind.Tool), Start)
			.ApplySignal(Signal("waiting", AgentSignalKind.Waiting), Start.AddSeconds(-5));
		Assert.Same(board.Ranked.First(session => session.State != AgentState.Listening), board.Lead);
		Assert.Equal("waiting", board.Lead?.SessionId);

		var tied = board.ApplySignal(Signal("waiting", AgentSignalKind.Waiting) with { Agent = AgentKind.Claude }, Start.AddSeconds(-5))
			.ApplySignal(Signal("waiting-2", AgentSignalKind.Waiting), Start.AddSeconds(-5));
		Assert.Same(tied.Ranked.First(session => session.State != AgentState.Listening), tied.Lead);
		Assert.Equal(3, tied.Sessions.Count(session => session.SessionId.StartsWith("waiting")));
		Assert.Equal("waiting", tied.Lead?.SessionId);

		var newer = tied.ApplySignal(Signal("working-new", AgentSignalKind.Tool), Start.AddSeconds(3))
			.ApplySignal(Signal("error", AgentSignalKind.Error), Start.AddSeconds(1));
		Assert.Same(newer.Ranked.First(session => session.State != AgentState.Listening), newer.Lead);
		Assert.Equal("waiting", newer.Lead?.SessionId);
	}
}
