using System.Text.Json;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Tests;

public sealed class AgentTranscriptReaderTests
{
	[Theory]
	[InlineData("")]
	[InlineData("{")]
	[InlineData("[]")]
	[InlineData("""{"type":"user","isSidechain":true,"message":{"content":"child"}}""")]
	[InlineData("""{"type":"user","isMeta":true,"message":{"content":"metadata"}}""")]
	[InlineData("""{"type":"user","message":{"content":"  <system>"}}""")]
	[InlineData("""{"type":"user","message":{"content":[{"type":"text","text":"skip"},{"type":"tool_result"}]}}""")]
	[InlineData("""{"type":"user","message":{"content":[{"type":"image"}]}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"user_message","message":" [Request interrupted by user]"}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"item_completed","item":{"type":"UserMessage","content":[{"text":" "}]}}}""")]
	[InlineData("""{"type":"response_item","payload":{"type":"message","role":"user","content":[{"text":"ignored"}]}}""")]
	public void IgnoredLinesDoNotStartOrResetATurn(string line)
	{
		Assert.False(AgentTranscriptReader.HasActivity(line));
		var summary = AgentTranscriptReader.Summarize([
			"""{"type":"user","message":{"content":"keep"}}""",
			"""{"type":"event_msg","payload":{"type":"agent_message","message":"reply"}}""",
			line
		]);

		Assert.Equal("keep", summary.Prompt);
		Assert.Equal("reply", summary.Reply);
	}

	[Theory]
	[InlineData("""{"type":"user","isMeta":"true","message":{"content":"  one two  "}}""")]
	[InlineData("""{"type":"user","message":{"content":[{"type":"text","text":"one"},{"type":"image"},{"type":"text","text":"two"}]}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"user_message","message":"one\ntwo"}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"item_completed","item":{"type":"UserMessage","content":[{"text":"one"},{"text":5},{"text":"two"}]}}}""")]
	public void UserMessagesSetTheActivityBoundaryAndDefaultName(string line)
	{
		Assert.True(AgentTranscriptReader.HasActivity(line));
		var summary = AgentTranscriptReader.Summarize([line]);
		Assert.Equal("one two", summary.Prompt);
		Assert.Equal(summary.Prompt, summary.FirstPrompt);
		Assert.Equal(summary.FirstPrompt, summary.Name);
	}

	[Fact]
	public void FirstFallbackTitleWinsUntilReplacedByANonBlankCustomTitle()
	{
		var aggregator = new AgentActivityAggregator();
		aggregator.Ingest([
			"""{"type":"summary","summary":" # **Summary**"}""",
			"""{"type":"agent-name","agentName":"ignored"}"""
		]);
		Assert.Equal("Summary", aggregator.AgentSummary.Title);

		aggregator.Ingest([
			"""{"type":"custom-title","customTitle":" > `New`\r\n- title"}""",
			"""{"type":"custom-title","customTitle":"  "}""",
			"""{"type":"summary","summary":"ignored"}"""
		]);
		Assert.Equal("New title", aggregator.AgentSummary.Name);
	}

	[Fact]
	public void NextPromptClearsTurnDataButKeepsTitleFirstPromptAndLastTodoProgress()
	{
		var aggregator = new AgentActivityAggregator();
		aggregator.Ingest([
			"""{"type":"agent-name","agentName":"Project"}""",
			"""{"type":"user","message":{"content":"first"}}""",
			"""
            {"type":"assistant","message":{"content":[
                {"type":"text","text":"answer"},
                {"type":"tool_use","name":"Edit","input":{"path":"src/file.cs"}},
                {"type":"tool_use","name":"Bash"}, {"type":"tool_use","name":"Read"},
                {"type":"tool_use","name":"Grep"}, {"type":"tool_use","name":"WebFetch"},
                {"type":"tool_use","name":"TodoWrite","input":{"todos":[{"status":"completed"},{"status":"pending"},null]}}
            ]}}
            """
		]);
		var first = aggregator.AgentSummary;
		aggregator.Ingest(["""{"type":"event_msg","payload":{"type":"user_message","message":"second"}}"""]);
		var second = aggregator.AgentSummary;

		Assert.Equal("Project", second.Title);
		Assert.Equal("first", second.FirstPrompt);
		Assert.Equal("second", second.Prompt);
		Assert.Equal("", second.Reply);
		Assert.True(second.Activity.IsEmpty);
		Assert.Empty(second.Steps!);
		Assert.Equal((1, 3), (second.TodoDone, second.TodoTotal));
		Assert.Equal("answer", first.Reply);
		Assert.Equal("file.cs", Assert.Single(first.Activity.EditedFiles));
		Assert.Equal(6, first.Steps!.Count);
		Assert.Equal(1, first.Activity.Other);
	}

	[Fact]
	public void AssistantUsesLastNonBlankTextAndIgnoresSidechains()
	{
		const string reply = """
            {"type":"assistant","message":{"content":[
                {"type":"text","text":"draft"},{"type":"text","text":"**Answer**\n> `here`"},{"type":"text","text":" "}
            ]}}
            """;
		Assert.False(AgentTranscriptReader.HasActivity(reply));
		var summary = AgentTranscriptReader.Summarize([
			reply,
			"""{"type":"assistant","isSidechain":true,"message":{"content":[{"type":"text","text":"skip"},{"type":"tool_use","name":"Read"}]}}"""
		]);
		Assert.Equal("Answer here", summary.Reply);
		Assert.True(summary.Activity.IsEmpty);
	}

	[Theory]
	[InlineData("""{"type":"response_item","payload":{"type":"message","role":"assistant","content":[{"text":"one"},{"text":"two"}]}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"item_completed","item":{"type":"AgentMessage","content":[{"text":"one"},{"text":"two"}]}}}""")]
	[InlineData("""{"type":"event_msg","payload":{"type":"agent_message","message":" one two "}}""")]
	public void CodexRepliesAreReadableEvenWhenThePromptIsOutsideThePreview(string line)
	{
		Assert.False(AgentTranscriptReader.HasActivity(line));
		Assert.Equal("one two", AgentTranscriptReader.Summarize([line]).Reply);
	}

	[Fact]
	public void CompletedItemsUseFirstChangedPathAndCountEditsWithoutPathsAsOther()
	{
		string[] items = [
			"""{"type":"FileChange","changes":{"src/a.cs":{},"src/b.cs":{}}}""",
			"""{"type":"FileChange","changes":[{}, {"path":"other\\a.cs"},{"path":"b.cs"}]}""",
			"""{"type":"FileChange","changes":[{"path":"src/A.cs"}]}""",
			"""{"type":"FileChange","changes":[]}""",
			"""{"type":"CommandExecution"}""",
			"""{"type":"Extension","kind":"webSearch"}""",
			"""{"type":"Extension","kind":"WebSearch"}""",
			"""{"type":"McpToolCall"}""",
			"""{"type":"Unknown"}"""
		];
		var summary = AgentTranscriptReader.Summarize(items.Select(item =>
			"""{"type":"event_msg","payload":{"type":"item_completed","item": """ + item + "}}"));

		Assert.Equal(["a.cs", "A.cs"], summary.Activity.EditedFiles);
		Assert.Equal(1, summary.Activity.Commands);
		Assert.Equal(1, summary.Activity.WebLookups);
		Assert.Equal(3, summary.Activity.Other);
		Assert.Equal(["a.cs", "a.cs", "A.cs", "", "", "", "", ""], summary.Steps!.Select(step => step.Target));
	}

	[Fact]
	public void ResponseCallsUseShellFallbackAndDoNotInventToolDetails()
	{
		const string shell = """{"type":"response_item","payload":{"type":"local_shell_call"}}""";
		Assert.False(AgentTranscriptReader.HasActivity(shell));
		var summary = AgentTranscriptReader.Summarize([
			shell,
			"""{"type":"response_item","payload":{"type":"custom_tool_call","name":"apply_patch"}}""",
			"""{"type":"response_item","payload":{"type":"function_call","name":"mcp__sample__find"}}"""
		]);
		Assert.Equal(1, summary.Activity.Commands);
		Assert.Equal(2, summary.Activity.Other);
		Assert.Equal([AgentToolKind.Command, AgentToolKind.Editing, AgentToolKind.Other], summary.Steps!.Select(step => step.Kind));
		Assert.All(summary.Steps!, step => Assert.Empty(step.Target));
	}

	[Fact]
	public void OnlyTwelveMostRecentStepsAreShownWhileCountersIncludeEveryTool()
	{
		var summary = AgentTranscriptReader.Summarize(Enumerable.Range(1, 14).Select(index =>
			ToolLine("Read", new { path = $"src/{index}.cs" })));

		Assert.Equal(14, summary.Activity.Reads);
		Assert.Equal(Enumerable.Range(3, 12).Select(index => $"{index}.cs"), summary.Steps!.Select(step => step.Target));
	}

	[Fact]
	public void PromptReplyAndTargetAreFlattenedAndClippedAtTheirOwnLimits()
	{
		string content = new('x', 1201);
		var summary = AgentTranscriptReader.Summarize([
			JsonSerializer.Serialize(new { type = "custom-title", customTitle = content }),
			JsonSerializer.Serialize(new { type = "user", message = new { content } }),
			JsonSerializer.Serialize(new { type = "event_msg", payload = new { type = "agent_message", message = content } }),
			ToolLine("Bash", new { description = new string('y', 58) + " more" })
		]);

		Assert.Equal(content[..79] + "…", summary.Title);
		Assert.Equal(summary.Title, summary.FirstPrompt);
		Assert.Equal(content[..399] + "…", summary.Prompt);
		Assert.Equal(content[..1199] + "…", summary.Reply);
		Assert.Equal(new string('y', 58) + "…", Assert.Single(summary.Steps!).Target);
	}

	[Fact]
	public void ToolTargetsUseDescriptionsPatternsHostsAndMcpNames()
	{
		var summary = AgentTranscriptReader.Summarize([
			ToolLine("Bash", new { command = "fallback", description = "preferred" }),
			ToolLine("exec", new { command = "fallback" }),
			ToolLine("Grep", new { path = "folder", pattern = "term" }),
			ToolLine("WebFetch", new { url = "https://sample.invalid/path", query = "ignored" }),
			ToolLine("WebSearch", new { url = "relative", query = "topic" }),
			ToolLine("Agent", new { description = "investigate" }),
			ToolLine("mcp__sample__find__extra", new { }),
			ToolLine("mcp__short", new { }),
			ToolLine("unknown", new { path = "ignored" })
		]);

		Assert.Equal(["preferred", "fallback", "term", "sample.invalid", "topic", "investigate", "sample: find", "mcp__short", "unknown"],
			summary.Steps!.Select(step => step.Target));
		Assert.Equal(2, summary.Activity.Commands);
		Assert.Equal(1, summary.Activity.Searches);
		Assert.Equal(2, summary.Activity.WebLookups);
		Assert.Equal(4, summary.Activity.Other);
	}

	private static string ToolLine(string name, object input) => JsonSerializer.Serialize(new
	{
		type = "assistant",
		message = new { content = new[] { new { type = "tool_use", name, input } } }
	});
}
