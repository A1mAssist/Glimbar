using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Tests;

// Localized titles share the process-wide language with the settings tests.
[Collection(nameof(SettingsWindowTests))]
public sealed class AgentSessionUiTests
{
	private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

	[Theory]
	[InlineData(AgentState.Waiting, "{0} needs you", "docs · Review", 9.5f, NoticeGlyph.Script)]
	[InlineData(AgentState.Error, "{0} stopped", "docs · Review", 0f, NoticeGlyph.Warning)]
	[InlineData(AgentState.Done, "{0} finished", "docs", 0f, NoticeGlyph.Script)]
	public void NotificationContentKeepsTheAgentLabelProjectAndTiming(AgentState state, string title,
		string expectedBody, float seconds, NoticeGlyph glyph)
	{
		var session = new AgentSession(AgentKind.Custom, "a", @"C:\work\docs\", state, "Review", Start, Start, null, label: "Scout");
		var notice = IslandController.GetAgentNotificationContent(session, 6.5f);
		Assert.Equal(GlimbarLocalization.TranslateFormat(title, "Scout"), notice.Title);
		Assert.Equal(expectedBody, notice.Body);
		Assert.Equal(seconds, notice.Seconds);
		Assert.Equal(glyph, notice.Glyph);
	}

	[Fact]
	public void EmptyProjectAndDetailShowOnlyTheAgentName()
	{
		var session = new AgentSession(AgentKind.Claude, "a", "", AgentState.Waiting, "", Start, Start, null);
		Assert.Equal("Claude Code", IslandController.GetAgentNotificationContent(session, 5).Body);
	}

	[Theory]
	[InlineData(null, true, false, false, true)]
	[InlineData(AgentSignalKind.Start, true, false, false, false)]
	[InlineData(AgentSignalKind.Done, true, false, false, false)]
	[InlineData(AgentSignalKind.Tool, true, false, true, true)]
	[InlineData(AgentSignalKind.Tool, false, false, false, true)]
	[InlineData(AgentSignalKind.Tool, true, true, true, false)]
	[InlineData(AgentSignalKind.Waiting, true, false, false, true)]
	[InlineData(AgentSignalKind.Error, true, false, false, true)]
	public void CompletionPopupAndUnreadBadgeHaveDifferentRules(AgentSignalKind? prior, bool notifyDone,
		bool isOpen, bool expectPopup, bool expectUnread)
	{
		var before = prior.HasValue ? Add(AgentSessionCollection.Empty, prior.Value) : AgentSessionCollection.Empty;
		var after = Add(before, AgentSignalKind.Done);
		var unread = new HashSet<string>();
		var popups = new List<AgentSession>();
		IslandController.ApplyAgentSessionChanges(before, after, isOpen ? (AgentKind.Claude, "a") : null,
			unread, notifyDone, popups.Add);

		Assert.Equal(expectUnread, unread.Contains("Claude:a"));
		if (expectPopup)
			Assert.Same(Assert.Single(after.Sessions), Assert.Single(popups));
		else
			Assert.Empty(popups);
	}

	[Theory]
	[InlineData(AgentSignalKind.Waiting, true, false)]
	[InlineData(AgentSignalKind.Error, true, false)]
	[InlineData(AgentSignalKind.Tool, false, false)]
	[InlineData(AgentSignalKind.Idle, false, true)]
	[InlineData(AgentSignalKind.End, false, false)]
	public void TransitionClearsStaleBadgesAndNotifiesOnlyOnEntry(AgentSignalKind kind, bool popup, bool keepUnread)
	{
		var before = Add(AgentSessionCollection.Empty, AgentSignalKind.Done);
		var after = Add(before, kind);
		var unread = new HashSet<string> { "Claude:a", "Claude:gone" };
		var popups = new List<AgentSession>();
		IslandController.ApplyAgentSessionChanges(before, after, (AgentKind.Claude, "a"), unread, false, popups.Add);
		Assert.DoesNotContain("Claude:gone", unread);
		Assert.Equal(keepUnread, unread.Contains("Claude:a"));
		if (popup)
			Assert.Same(Assert.Single(after.Sessions), Assert.Single(popups));
		else
			Assert.Empty(popups);

		var updated = after.ApplySignal(new AgentSignal(AgentKind.Claude, "a", "", kind, "changed detail"), Start.AddSeconds(2));
		IslandController.ApplyAgentSessionChanges(after, updated, null, unread, true, _ => Assert.Fail("Repeated popup"));
		Assert.Equal(keepUnread, unread.Contains("Claude:a"));
	}

	[Fact]
	public void NotificationsUseExactKeysEvenWhenDetailViewCanFollowTheSameProcess()
	{
		var before = Add(AgentSessionCollection.Empty, AgentSignalKind.Tool, "old");
		before = Add(before, AgentSignalKind.Tool, "new", AgentKind.Codex);
		var after = Add(before, AgentSignalKind.End, "old");
		after = Add(after, AgentSignalKind.Done, "new");
		var unread = new HashSet<string>();
		IslandController.ApplyAgentSessionChanges(before, after, (AgentKind.Codex, "new"), unread, true,
			_ => Assert.Fail("A different session finished"));
		Assert.Equal("Claude:new", Assert.Single(unread));
		Assert.Equal("Claude:new", IslandController.FindAgentSession(after, (AgentKind.Claude, "old"), 42)?.Key);
	}

	[Fact]
	public void DetailViewPrefersExactIdentityThenTheLatestMatchingAgentAndProcess()
	{
		var board = Add(AgentSessionCollection.Empty, AgentSignalKind.Tool, "exact", pid: 17);
		board = Add(board, AgentSignalKind.Start, "older", seconds: 1);
		board = Add(board, AgentSignalKind.Start, "latest", seconds: 2);
		board = Add(board, AgentSignalKind.Start, "different", AgentKind.Codex, seconds: 3);
		board = Add(board, AgentSignalKind.Start, "no-pid", pid: null, seconds: 4);

		Assert.Equal("exact", IslandController.FindAgentSession(board, (AgentKind.Claude, "exact"), 42)?.SessionId);
		Assert.Equal("latest", IslandController.FindAgentSession(board, (AgentKind.Claude, "missing"), 42)?.SessionId);
		Assert.Null(IslandController.FindAgentSession(board, (AgentKind.Claude, "missing")));
		Assert.Null(IslandController.FindAgentSession(board, (AgentKind.Claude, "missing"), 99));
	}

	[Fact]
	public void RowOrderKeepsUnreadCompletionsAheadOfWorkWhileThePillTracksTheLead()
	{
		var board = Add(AgentSessionCollection.Empty, AgentSignalKind.Done, "completed");
		board = Add(board, AgentSignalKind.Tool, "working", seconds: 1);
		board = board.ExpireStale(Start + AgentSessionCollection.DoneResetDelay);
		var panel = new AgentsPanelState(board, Start.AddSeconds(5), true, Unseen: ["Claude:completed"]);
		Assert.Equal("working", panel.Lead?.SessionId);
		Assert.True(IslandController.IsAgentPillActive(board));
		Assert.Equal(["completed", "working"], panel.Ordered.Select(session => session.SessionId));

		board = Add(board, AgentSignalKind.Error, "error", seconds: 6);
		board = Add(board, AgentSignalKind.Waiting, "waiting", seconds: 7);
		panel.Board = board;
		Assert.Equal("waiting", panel.Lead?.SessionId);
		Assert.Equal(["waiting", "error", "completed", "working"], panel.Ordered.Select(session => session.SessionId));
	}

	[Fact]
	public void CompletedLeadHidesThePillEvenWhenAnotherSessionIsStale()
	{
		var stale = Add(AgentSessionCollection.Empty, AgentSignalKind.Prompt).ExpireStale(Start + AgentSessionCollection.WorkingStaleTimeout);
		Assert.Equal(AgentState.Unknown, Assert.Single(stale.Sessions).State);
		Assert.True(IslandController.IsAgentPillActive(stale));
		var done = Add(stale, AgentSignalKind.Done, "done", seconds: 601);
		Assert.False(IslandController.IsAgentPillActive(done));
		Assert.False(IslandController.IsAgentPillActive(AgentSessionCollection.Empty));
		Assert.False(IslandController.IsAgentPillActive(Add(AgentSessionCollection.Empty, AgentSignalKind.Idle)));
	}

	[Fact]
	public void ReplyConfirmationChecksForNewQuestionsAcrossSessionsOfTheSameAgentAndProcess()
	{
		var board = Add(AgentSessionCollection.Empty, AgentSignalKind.Tool);
		board = Add(board, AgentSignalKind.Waiting, "other-agent", AgentKind.Codex);
		board = Add(board, AgentSignalKind.Waiting, "other-process", pid: 81);
		Assert.False(IslandController.IsAgentWaitingForInput(board, AgentKind.Claude, 42));

		var duringDialog = Add(board, AgentSignalKind.Waiting, "question");
		Assert.True(IslandController.IsAgentWaitingForInput(duringDialog, AgentKind.Claude, 42));
		var answered = Add(duringDialog, AgentSignalKind.Idle, "question");
		Assert.False(IslandController.IsAgentWaitingForInput(answered, AgentKind.Claude, 42));
	}

	[Fact]
	public void ReplyPreviewPreservesShortTextAndNeverSplitsASurrogatePair()
	{
		Assert.Equal("", IslandController.GetAgentReplyPreview(null));
		string atLimit = new('a', 160);
		Assert.Equal(atLimit, IslandController.GetAgentReplyPreview(atLimit));
		Assert.Equal(new string('a', 159) + "…", IslandController.GetAgentReplyPreview(atLimit + "!"));
		string prefix = new('a', 158);
		Assert.Equal(prefix + "…", IslandController.GetAgentReplyPreview(prefix + "🌍!"));
	}

	private static AgentSessionCollection Add(AgentSessionCollection board, AgentSignalKind kind, string id = "a",
		AgentKind agent = AgentKind.Claude, int? pid = 42, int seconds = 0) =>
		board.ApplySignal(new AgentSignal(agent, id, "", kind, pid: pid), Start.AddSeconds(seconds));
}
