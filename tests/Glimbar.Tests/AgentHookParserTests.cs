using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class AgentHookParserTests
{
	[Theory]
	[InlineData(AgentKind.Claude, "")]
	[InlineData(AgentKind.Codex, " \t ")]
	[InlineData(AgentKind.Hermes, "{")]
	[InlineData(AgentKind.Antigravity, "[]")]
	public void ParseHook_RejectsBlankMalformedAndNonObjectPayloads(AgentKind agent, string payload)
	{
		Assert.Null(AgentHookParser.ParseHook(agent, payload, 17));
	}

	[Fact]
	public void ParseHook_RejectsUnknownAgentAndCaseMismatchedEvent()
	{
		const string start = """{"hook_event_name":"SessionStart"}""";
		Assert.Null(AgentHookParser.ParseHook((AgentKind)int.MaxValue, start, 17));
		Assert.Null(AgentHookParser.ParseHook(AgentKind.Custom, start, 17));
		Assert.Null(AgentHookParser.ParseHook(
			AgentKind.Claude,
			"""{"hook_event_name":"sessionstart"}""",
			17));
	}

	[Fact]
	public void ParseHook_ClaudeSessionStartPreservesProcessAndTranscriptFields()
	{
		const string payload = """
            {"hook_event_name":"SessionStart","session_id":"claude-1","cwd":"C:\\work","transcript_path":"C:\\work\\session.jsonl"}
            """;
		var expected = new AgentSignal(AgentKind.Claude, "claude-1", @"C:\work", AgentSignalKind.Start,
			pid: 314, transcript: @"C:\work\session.jsonl");

		Assert.Equal(expected, AgentHookParser.ParseHook(AgentKind.Claude, payload, 314));
	}

	[Theory]
	[InlineData("""{"hook_event_name":"StopFailure","error":"rate_limit"}""", AgentSignalKind.Error, "Hit a rate limit")]
	[InlineData("""{"hook_event_name":"PostToolUseFailure","is_interrupt":true}""", AgentSignalKind.Idle, "")]
	[InlineData("""{"hook_event_name":"PostToolUseFailure","is_interrupt":"true"}""", AgentSignalKind.Tool, "")]
	[InlineData("""{"hook_event_name":"Stop","background_tasks":[{}]}""", AgentSignalKind.Tool, "Background tasks")]
	[InlineData("""{"hook_event_name":"Stop","background_tasks":[]}""", AgentSignalKind.Done, "")]
	public void Claude_UsesTypedFailureAndStopFields(string json, AgentSignalKind kind, string detail)
	{
		Assert.Equal(new AgentSignal(AgentKind.Claude, "", "", kind, detail),
			AgentHookParser.ParseHook(AgentKind.Claude, json, null));
	}

	[Theory]
	[InlineData("permission_prompt", "Needs PERMISSION TO USE Edit...", AgentSignalKind.Waiting, "Allow Edit?")]
	[InlineData("quota_auto_resume_stale", "", AgentSignalKind.Waiting, "Needs your input")]
	[InlineData("quota_auto_resume_fired", "ignored", AgentSignalKind.Tool, "")]
	[InlineData("quota_auto_resume_disabled", "ignored", AgentSignalKind.Error, "Out of quota")]
	public void Claude_NotificationTypeSelectsTheStatusAndMessage(
		string type, string message, AgentSignalKind kind, string detail)
	{
		string json = $$"""{"hook_event_name":"Notification","notification_type":"{{type}}","message":"{{message}}"}""";

		Assert.Equal(new AgentSignal(AgentKind.Claude, "", "", kind, detail),
			AgentHookParser.ParseHook(AgentKind.Claude, json, null));
	}

	[Fact]
	public void ParseHook_ClaudePermissionRequestIsSuppressedWhenAgentIdIsPresent()
	{
		Assert.Null(AgentHookParser.ParseHook(
			AgentKind.Claude,
			"""{"hook_event_name":"PermissionRequest","agent_id":"child-1","tool_name":"Bash"}""",
			null));
	}

	[Fact]
	public void Claude_InvalidAgentIdEncodingStillFailsBeforeEventDispatch()
	{
		const string json = """{"hook_event_name":"SessionStart","agent_id":"\uD800"}""";
		Assert.Throws<InvalidOperationException>(() => AgentHookParser.ParseHook(AgentKind.Claude, json, null));
	}

	[Fact]
	public void ParseHook_CodexPrefersSessionIdAndRecognizesTurnCompletionBeforeHookEvent()
	{
		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseHook(
			AgentKind.Codex,
			"""{"session_id":"session-1","thread-id":"thread-1","type":"agent-turn-complete","hook_event_name":"Interrupt"}""",
			27));

		Assert.Equal("session-1", signal.SessionId);
		Assert.Equal(AgentSignalKind.Done, signal.Kind);
		Assert.Equal(27, signal.Pid);
	}

	[Theory]
	[InlineData(AgentKind.Claude, """{"hook_event_name":"PreToolUse","tool_name":"Bash"}""", "", "Running a command")]
	[InlineData(AgentKind.Codex, """{"hook_event_name":"PreToolUse","tool_name":"mcp__docs__find"}""", "codex", "Using docs")]
	[InlineData(AgentKind.Codex, """{"hook_event_name":"PreToolUse","thread-id":"t1","tool_name":"read_file","tool_input":{"file_path":"src/a.cs","path":"b.cs"}}""", "t1", "Reading a.cs")]
	[InlineData(AgentKind.Hermes, """{"hook_event_name":"pre_tool_call","extra":{"session_key":"h1"},"tool_name":"patch","tool_input":{"path":"src\\file.cs"}}""", "h1", "Editing file.cs")]
	public void SharedToolDescriptions_KeepEachAgentsSessionFallback(
		AgentKind agent, string json, string sessionId, string detail)
	{
		Assert.Equal(new AgentSignal(agent, sessionId, "", AgentSignalKind.Tool, detail),
			AgentHookParser.ParseHook(agent, json, null));
	}

	[Theory]
	[InlineData("""{"completed":true,"interrupted":true}""", AgentSignalKind.Done, "")]
	[InlineData("""{"interrupted":true}""", AgentSignalKind.Idle, "")]
	[InlineData("{}", AgentSignalKind.Error, "The turn did not finish")]
	public void ParseHook_HermesSessionEndDistinguishesCompletedInterruptedAndFailedTurns(
		string extra,
		AgentSignalKind expectedKind,
		string expectedDetail)
	{
		string json = $$"""{"hook_event_name":"on_session_end","session_id":"hermes-1","extra":{{extra}} }""";

		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseHook(AgentKind.Hermes, json, null));

		Assert.Equal("hermes-1", signal.SessionId);
		Assert.Equal(expectedKind, signal.Kind);
		Assert.Equal(expectedDetail, signal.Detail);
	}

	[Fact]
	public void Antigravity_ToolCallTakesPriorityAndOnlyTheFirstWorkspaceIsConsidered()
	{
		const string payload = """
            {
              "conversationId":"c1", "workspacePaths":[null,"second"], "transcriptPath":"trace.jsonl",
              "toolCall":{"name":"view_file","args":{"AbsolutePath":"src/a.cs","TargetFile":"b.cs"}},
              "executionNum":1, "error":"ignored", "invocationNum":2
            }
            """;
		var expected = new AgentSignal(AgentKind.Antigravity, "c1", "", AgentSignalKind.Tool,
			"Reading a.cs", transcript: "trace.jsonl");

		Assert.Equal(expected, AgentHookParser.ParseHook(AgentKind.Antigravity, payload, null));
	}

	[Fact]
	public void ParseHook_AntigravityRequiresConversationIdAndUsesWorkspaceAndErrorFields()
	{
		Assert.Null(AgentHookParser.ParseHook(
			AgentKind.Antigravity,
			"""{"executionNum":1,"workspacePaths":["C:\\work"]}""",
			null));

		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseHook(
			AgentKind.Antigravity,
			"""{"conversationId":"conversation-1","workspacePaths":["C:\\work"],"executionNum":1,"fullyIdle":false,"error":"tool failed"}""",
			9));

		Assert.Equal("conversation-1", signal.SessionId);
		Assert.Equal("C:\\work", signal.Folder);
		Assert.Equal(AgentSignalKind.Error, signal.Kind);
		Assert.Equal("Error: tool failed", signal.Detail);
		Assert.Equal(9, signal.Pid);
	}

	[Theory]
	[InlineData("false", AgentSignalKind.Tool, "Background tasks")]
	[InlineData("\"false\"", AgentSignalKind.Done, "")]
	public void Antigravity_OnlyLiteralFalseKeepsBackgroundTasksActive(
		string fullyIdle, AgentSignalKind kind, string detail)
	{
		string json = $$"""{"conversationId":"c1","terminationReason":null,"fullyIdle":{{fullyIdle}} }""";

		Assert.Equal(new AgentSignal(AgentKind.Antigravity, "c1", "", kind, detail),
			AgentHookParser.ParseHook(AgentKind.Antigravity, json, null));
	}

	[Fact]
	public void ParseCustomSignal_PayloadValuesOverrideMetadataAndAreSanitized()
	{
		var metadata = new Dictionary<string, string>
		{
			["event"] = "done",
			["session"] = "metadata-session"
		};

		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseCustomSignal(
			"local",
			"""{"event":"WAITING","session":"  work\u200B-1  ","cwd":" C:\\work ","detail":"needs\n\u0001approval"}""",
			metadata,
			42));

		Assert.Equal(AgentKind.Custom, signal.Agent);
		Assert.Equal("local/work-1", signal.SessionId);
		Assert.Equal("C:\\work", signal.Folder);
		Assert.Equal(AgentSignalKind.Waiting, signal.Kind);
		Assert.Equal("needs approval", signal.Detail);
		Assert.Equal(42, signal.Pid);
		Assert.Equal("local", signal.Label);
	}

	[Theory]
	[InlineData("")]
	[InlineData("null")]
	[InlineData("""{"event":"","session":123}""")]
	public void CustomSignal_EmptyOrNonStringFieldsFallBackToMetadata(string json)
	{
		var metadata = new Dictionary<string, string>
		{
			["event"] = "thinking",
			["session"] = "metadata-session"
		};

		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseCustomSignal("local", json, metadata, null));

		Assert.Equal("local/metadata-session", signal.SessionId);
		Assert.Equal(AgentSignalKind.Prompt, signal.Kind);
		Assert.Equal("Thinking", signal.Detail);
	}

	[Theory]
	[InlineData("{")]
	[InlineData("""{"hook_event_name":"Unknown","event":"working"}""")]
	[InlineData("""{"event":" done "}""")]
	public void CustomSignal_DoesNotRescueInvalidPayloadsWithAMetadataEvent(string json)
	{
		var metadata = new Dictionary<string, string> { ["event"] = "done" };
		Assert.Null(AgentHookParser.ParseCustomSignal("local", json, metadata, null));
	}

	[Theory]
	[InlineData("C:/work/session.JSONL", "C:/work/session.JSONL")]
	[InlineData("session.jsonl", "")]
	[InlineData("C:/work/session.json", "")]
	public void CustomSignal_ForwardedClaudeHooksUseScopedSessionsAndOnlyAbsoluteJsonlPaths(
		string path, string transcript)
	{
		string json = $$"""
            {"hook_event_name":"UserPromptSubmit","event":"done","session_id":"\u200B ",
             "cwd":"invalid\u0001folder","transcript_path":"{{path}}"}
            """;
		var expected = new AgentSignal(AgentKind.Custom, "local/main", "", AgentSignalKind.Prompt,
			"Thinking", 42, transcript, "local");

		Assert.Equal(expected, AgentHookParser.ParseCustomSignal("local", json, new Dictionary<string, string>(), 42));
	}

	[Theory]
	[InlineData(60)]
	[InlineData(61)]
	public void CustomSignal_OnlyDetailsOverSixtyCharactersGetAnEllipsis(int length)
	{
		string longDetail = new('x', length);
		AgentSignal signal = Assert.IsType<AgentSignal>(AgentHookParser.ParseCustomSignal(
			"local",
			$$"""{"event":"working","session":"s","detail":"{{longDetail}}"}""",
			new Dictionary<string, string>(),
			null));

		Assert.Equal(length == 60 ? longDetail : new string('x', 59) + "…", signal.Detail);
	}
}
