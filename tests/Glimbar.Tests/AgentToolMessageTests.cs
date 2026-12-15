using System.Text.Json;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class AgentToolMessageTests
{
	[Theory]
	[InlineData(AgentToolKind.Editing, "Editing first.cs", "Edit", "MultiEdit", "Write", "NotebookEdit", "apply_patch", "patch", "write_file")]
	[InlineData(AgentToolKind.Command, "Running a command", "Bash", "shell", "exec_command", "PowerShell", "local_shell", "terminal")]
	[InlineData(AgentToolKind.Command, "Using exec", "exec")]
	[InlineData(AgentToolKind.Reading, "Reading first.cs", "Read", "read_file")]
	[InlineData(AgentToolKind.Searching, "Searching the code", "Grep", "Glob", "LS", "search_files")]
	[InlineData(AgentToolKind.Web, "Looking on the web", "WebSearch", "WebFetch", "web_search", "web_extract")]
	[InlineData(AgentToolKind.Subagent, "Handing work to a subagent", "Task", "Agent", "delegate_task")]
	[InlineData(AgentToolKind.Planning, "Planning", "TodoWrite", "todo")]
	[InlineData(AgentToolKind.Planning, "Using update_plan", "update_plan")]
	[InlineData(AgentToolKind.Other, "Using read", "read")]
	[InlineData(AgentToolKind.Other, "Using sample", "mcp__sample", "mcp__sample__find", "mcp__sample__find__extra")]
	[InlineData(AgentToolKind.Other, "Working", "")]
	public void HookTextAndTranscriptStepsKeepTheirOwnToolConventions(
		AgentToolKind expectedKind, string expectedDetail, params string[] names)
	{
		var input = new { file_path = @"src\nested/first.cs\", path = "second.cs" };
		foreach (string name in names)
		{
			string hook = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", tool_name = name, tool_input = input });
			var signal = AgentHookParser.ParseHook(AgentKind.Claude, hook, 17);
			Assert.Equal(new AgentSignal(AgentKind.Claude, "", "", AgentSignalKind.Tool, expectedDetail, 17), signal);

			string transcript = JsonSerializer.Serialize(new
			{
				type = "assistant",
				message = new { content = new[] { new { type = "tool_use", name, input } } }
			});
			var summary = AgentTranscriptReader.Summarize([transcript]);
			var step = Assert.Single(summary.Steps!);
			Assert.Equal(expectedKind, step.Kind);
			if (expectedKind is AgentToolKind.Editing or AgentToolKind.Reading)
				Assert.Equal("first.cs", step.Target);
		}
	}

	[Theory]
	[InlineData("view_code_item", "Reading sample.cs")]
	[InlineData("multi_replace_file_content", "Editing sample.cs")]
	[InlineData("codebase_search", "Searching the code")]
	[InlineData("send_command_input", "Running a command")]
	[InlineData("browser_subagent", "Looking on the web")]
	[InlineData("Read", "Reading fallback.cs")]
	[InlineData("Edit", "Editing fallback.cs")]
	public void AntigravityUsesItsOwnArgumentNamesBeforeFallingBackToSharedTools(string name, string detail)
	{
		var args = new { AbsolutePath = "", TargetFile = "src/sample.cs", path = "src/fallback.cs" };
		string payload = JsonSerializer.Serialize(new { conversationId = "sample", toolCall = new { name, args } });
		Assert.Equal(new AgentSignal(AgentKind.Antigravity, "sample", "", AgentSignalKind.Tool, detail),
			AgentHookParser.ParseHook(AgentKind.Antigravity, payload, null));
	}

	[Theory]
	[InlineData("Read", "Reading files")]
	[InlineData("Write", "Editing files")]
	[InlineData("mcp____find", "Using")]
	public void CodexFallsBackWhenToolInputIsMissing(string tool, string detail)
	{
		string payload = $$"""{"hook_event_name":"PreToolUse","tool_name":"{{tool}}"}""";
		Assert.Equal(new AgentSignal(AgentKind.Codex, "codex", "", AgentSignalKind.Tool, detail),
			AgentHookParser.ParseHook(AgentKind.Codex, payload, null));
	}

	[Theory]
	[InlineData("PermissionRequest", null, "", AgentSignalKind.Waiting, "Allow Read?")]
	[InlineData("Stop", AgentSignalKind.Tool, "Background tasks", AgentSignalKind.Done, "")]
	[InlineData("Interrupt", null, "", AgentSignalKind.Idle, "")]
	[InlineData("PostToolUseFailure", AgentSignalKind.Idle, "", null, "")]
	[InlineData("PostToolUse", AgentSignalKind.Tool, "", AgentSignalKind.Tool, "")]
	public void SharedEventNamesRespectEachAgentsOverrides(string eventName,
		AgentSignalKind? claudeKind, string claudeDetail, AgentSignalKind? codexKind, string codexDetail)
	{
		string payload = $$"""
            {"hook_event_name":"{{eventName}}","session_id":"sample","agent_id":"child","tool_name":"Read",
             "background_tasks":[{}],"is_interrupt":true,"cwd":"project","transcript_path":"sample.jsonl"}
            """;

		Assert.Equal(claudeKind is { } claude
				? new AgentSignal(AgentKind.Claude, "sample", "project", claude, claudeDetail, 17, "sample.jsonl") : null,
			AgentHookParser.ParseHook(AgentKind.Claude, payload, 17));
		Assert.Equal(codexKind is { } codex
				? new AgentSignal(AgentKind.Codex, "sample", "project", codex, codexDetail, 17, "sample.jsonl") : null,
			AgentHookParser.ParseHook(AgentKind.Codex, payload, 17));
	}

	[Fact]
	public void ForwardedNotificationsKeepClaudeTextButUseTheCustomSessionIdentity()
	{
		const string payload = """
            {"hook_event_name":"Notification","notification_type":"permission_prompt","message":"Permission to use Read.",
             "session_id":" demo ","cwd":" project ","event":"done"}
            """;
		var expected = new AgentSignal(AgentKind.Custom, "sample/demo", "project", AgentSignalKind.Waiting,
			"Allow Read?", 17, label: "sample");
		Assert.Equal(expected, AgentHookParser.ParseCustomSignal("sample", payload, new Dictionary<string, string>(), 17));
	}

	[Fact]
	public void UnrecognizedClaudeEventDoesNotReadUnusedSignalFields()
	{
		const string payload = """{"hook_event_name":"Unknown","cwd":"\uD800","transcript_path":"\uD800"}""";
		Assert.Null(AgentHookParser.ParseHook(AgentKind.Claude, payload, null));
	}
}
