using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using static Glimbar.Core.Agents.Activity.AgentMessageFields;

namespace Glimbar.Core.Agents.Activity;

public static class AgentTranscriptReader
{
	private const int MaxTitleLength = 80;
	private const int MaxPromptLength = 400;
	private const int MaxReplyLength = 1200;
	private const int MaxSteps = 12;
	private const int MaxStepTextLength = 60;

	public enum ToolKind
	{
		Edit,
		Command,
		Read,
		Search,
		Web,
		Other
	}

	public static AgentSummary Summarize(IEnumerable<string> transcriptLines)
	{
		var aggregator = new AgentActivityAggregator();
		aggregator.Ingest(transcriptLines);
		return aggregator.AgentSummary;
	}

	internal static AgentSummary SummarizeUtf8(IEnumerable<ReadOnlyMemory<byte>> transcriptLines)
	{
		var aggregator = new AgentActivityAggregator();
		aggregator.IngestUtf8(transcriptLines);
		return aggregator.AgentSummary;
	}

	internal static string ReadTitleUtf8(IEnumerable<ReadOnlyMemory<byte>> transcriptLines)
	{
		var state = new AgentTranscriptReaderState();
		foreach (ReadOnlyMemory<byte> line in transcriptLines)
			TryReadTitleLineUtf8(line, state);
		return state.Title;
	}

	internal static string ReadHeaderNameUtf8(IEnumerable<ReadOnlyMemory<byte>> transcriptLines)
	{
		var state = new AgentTranscriptReaderState();
		foreach (ReadOnlyMemory<byte> line in transcriptLines)
		{
			if (line.IsEmpty)
				continue;
			EnvelopeKind kind = ScanEnvelope(line.Span, out bool parsed);
			if (!parsed)
			{
				TryReadLine(Encoding.UTF8.GetString(line.Span), state);
				continue;
			}
			if (kind is not (EnvelopeKind.CustomTitle or EnvelopeKind.AgentName or EnvelopeKind.Summary
				or EnvelopeKind.User or EnvelopeKind.EventMessage))
				continue;
			using JsonDocument document = JsonDocument.Parse(line);
			ReadEnvelope(document.RootElement, state);
		}
		return state.HasTitle ? state.Title : state.FirstPrompt;
	}

	// The preview reader scans backwards for the most recent user turn.
	public static bool HasActivity(string line)
	{
		var state = new AgentTranscriptReaderState();
		return TryReadLine(line, state) && state.HasUserPrompt;
	}

	internal static bool HasActivity(ReadOnlyMemory<byte> line)
	{
		if (line.IsEmpty)
			return false;
		EnvelopeKind kind = ScanEnvelope(line.Span, out bool parsed);
		if (!parsed)
			return HasActivity(Encoding.UTF8.GetString(line.Span));
		if (kind is not (EnvelopeKind.User or EnvelopeKind.EventMessage))
			return false;
		try
		{
			var state = new AgentTranscriptReaderState();
			using JsonDocument document = JsonDocument.Parse(line);
			ReadEnvelope(document.RootElement, state);
			return state.HasUserPrompt;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	internal static bool TryReadLine(string line, AgentTranscriptReaderState state)
	{
		if (string.IsNullOrWhiteSpace(line))
			return false;

		try
		{
			using var document = JsonDocument.Parse(line);
			ReadEnvelope(document.RootElement, state);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	internal static bool TryReadLine(ReadOnlyMemory<byte> line, AgentTranscriptReaderState state)
	{
		if (line.IsEmpty)
			return false;
		EnvelopeKind kind = ScanEnvelope(line.Span, out bool parsed);
		if (!parsed)
			return TryReadLine(Encoding.UTF8.GetString(line.Span), state);
		if (kind == EnvelopeKind.Other)
			return true;
		using JsonDocument document = JsonDocument.Parse(line);
		ReadEnvelope(document.RootElement, state);
		return true;
	}

	private static void TryReadTitleLineUtf8(ReadOnlyMemory<byte> line, AgentTranscriptReaderState state)
	{
		if (line.IsEmpty)
			return;
		ReadOnlySpan<byte> json = line.Span;
		if (json.IndexOf("\\u"u8) < 0
			&& json.IndexOf("custom-title"u8) < 0
			&& json.IndexOf("agent-name"u8) < 0
			&& json.IndexOf("summary"u8) < 0)
			return;
		EnvelopeKind kind = ScanEnvelope(json, out bool parsed);
		if (!parsed)
		{
			TryReadLine(Encoding.UTF8.GetString(line.Span), state);
			return;
		}
		if (kind is not (EnvelopeKind.CustomTitle or EnvelopeKind.AgentName or EnvelopeKind.Summary))
			return;
		using JsonDocument document = JsonDocument.Parse(line);
		ReadEnvelope(document.RootElement, state);
	}

	private static EnvelopeKind ScanEnvelope(ReadOnlySpan<byte> json, out bool parsed)
	{
		parsed = false;
		try
		{
			Utf8JsonReader reader = new(json);
			if (!reader.Read())
				return EnvelopeKind.Other;
			bool rootClosed = reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray);
			EnvelopeKind kind = EnvelopeKind.Other;
			while (true)
			{
				if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1
					&& reader.ValueTextEquals("type"u8))
				{
					if (!reader.Read())
						return EnvelopeKind.Other;
					kind = reader.TokenType == JsonTokenType.String ? ClassifyEnvelope(ref reader) : EnvelopeKind.Other;
				}
				if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray && reader.CurrentDepth == 0)
					rootClosed = true;
				if (!reader.Read())
					break;
				if (rootClosed)
					return EnvelopeKind.Other;
			}
			parsed = rootClosed;
			return kind;
		}
		catch (JsonException)
		{
			return EnvelopeKind.Other;
		}
	}

	private static EnvelopeKind ClassifyEnvelope(ref Utf8JsonReader reader)
	{
		if (reader.ValueTextEquals("custom-title"u8))
			return EnvelopeKind.CustomTitle;
		if (reader.ValueTextEquals("agent-name"u8))
			return EnvelopeKind.AgentName;
		if (reader.ValueTextEquals("summary"u8))
			return EnvelopeKind.Summary;
		if (reader.ValueTextEquals("user"u8))
			return EnvelopeKind.User;
		if (reader.ValueTextEquals("assistant"u8))
			return EnvelopeKind.Assistant;
		if (reader.ValueTextEquals("event_msg"u8))
			return EnvelopeKind.EventMessage;
		if (reader.ValueTextEquals("response_item"u8))
			return EnvelopeKind.ResponseItem;
		return EnvelopeKind.Other;
	}

	private enum EnvelopeKind
	{
		Other,
		CustomTitle,
		AgentName,
		Summary,
		User,
		Assistant,
		EventMessage,
		ResponseItem
	}

	private static void ReadEnvelope(JsonElement root, AgentTranscriptReaderState state)
	{
		switch (GetString(root, "type"))
		{
			case "custom-title":
				state.SetTitle(GetString(root, "customTitle"));
				break;
			case "agent-name" when !state.HasTitle:
				state.SetTitle(GetString(root, "agentName"));
				break;
			case "summary" when !state.HasTitle:
				state.SetTitle(GetString(root, "summary"));
				break;
			case "user" when !IsTrue(root, "isSidechain") && !IsTrue(root, "isMeta"):
				ReadClaudeUserMessage(GetObject(root, "message"), state);
				break;
			case "assistant" when !IsTrue(root, "isSidechain"):
				ReadClaudeAssistantMessage(GetObject(root, "message"), state);
				break;
			case "event_msg":
				ReadCodexEvent(GetObject(root, "payload"), state);
				break;
			case "response_item":
				ReadCodexResponse(GetObject(root, "payload"), state);
				break;
		}
	}

	private static void ReadClaudeUserMessage(JsonElement message, AgentTranscriptReaderState state)
	{
		var content = GetField(message, "content");
		if (content.ValueKind == JsonValueKind.String)
		{
			state.StartTurn(content.GetString() ?? "");
			return;
		}
		if (content.ValueKind != JsonValueKind.Array)
			return;

		var parts = new List<string>();
		foreach (var block in content.EnumerateArray())
		{
			switch (GetString(block, "type"))
			{
				case "tool_result":
					// A tool result makes the entire message a continuation of the current turn.
					return;
				case "text":
					parts.Add(GetString(block, "text"));
					break;
			}
		}
		state.StartTurn(string.Join(" ", parts));
	}

	private static void ReadClaudeAssistantMessage(JsonElement message, AgentTranscriptReaderState state)
	{
		if (!TryGetArray(message, "content", out var content))
			return;

		foreach (var block in content.EnumerateArray())
		{
			switch (GetString(block, "type"))
			{
				case "text":
					state.RecordReply(GetString(block, "text"));
					break;
				case "tool_use":
					ReadToolUse(GetString(block, "name"), GetObject(block, "input"), state);
					break;
			}
		}
	}

	private static void ReadToolUse(string name, JsonElement input, AgentTranscriptReaderState state)
	{
		if (name == "TodoWrite" && TryGetArray(input, "todos", out var todos))
			state.UpdateTodos(todos);

		string fileName = GetToolFileName(input);
		AgentToolKind kind = ClassifyTranscriptTool(name);
		string detail = kind switch
		{
			AgentToolKind.Command => GetString(input, "description") is { Length: > 0 } description
				? description : GetString(input, "command"),
			AgentToolKind.Searching => GetString(input, "pattern"),
			AgentToolKind.Web => Uri.TryCreate(GetString(input, "url"), UriKind.Absolute, out var url)
				? url.Host : GetString(input, "query"),
			AgentToolKind.Subagent => GetString(input, "description"),
			AgentToolKind.Other when name.StartsWith("mcp__", StringComparison.Ordinal)
				&& name.Split("__") is [_, var server, var tool, ..] => $"{server}: {tool}",
			AgentToolKind.Other => name,
			_ => ""
		};
		state.RecordStep(kind, detail.Length > 0 ? detail : fileName);
	}

	// These two aliases appear as plain tool names in live hook descriptions.
	private static AgentToolKind ClassifyTranscriptTool(string name) => name switch
	{
		"exec" => AgentToolKind.Command,
		"update_plan" => AgentToolKind.Planning,
		_ => ClassifySharedTool(name)
	};

	private static void ReadCodexResponse(JsonElement payload, AgentTranscriptReaderState state)
	{
		switch (GetString(payload, "type"))
		{
			case "message" when GetString(payload, "role") == "assistant":
				state.RecordReply(ReadCodexContent(payload));
				break;
			case "function_call" or "custom_tool_call" or "local_shell_call":
				string name = GetString(payload, "name");
				state.RecordStep(name.Length > 0 ? ClassifyTranscriptTool(name) : AgentToolKind.Command);
				break;
		}
	}

	private static void ReadCodexEvent(JsonElement payload, AgentTranscriptReaderState state)
	{
		switch (GetString(payload, "type"))
		{
			case "user_message":
				state.StartTurn(GetString(payload, "message"));
				break;
			case "agent_message":
				state.RecordReply(GetString(payload, "message"));
				break;
			case "item_completed":
				ReadCompletedItem(GetObject(payload, "item"), state);
				break;
		}
	}

	private static void ReadCompletedItem(JsonElement item, AgentTranscriptReaderState state)
	{
		switch (GetString(item, "type"))
		{
			case "UserMessage":
				state.StartTurn(ReadCodexContent(item));
				break;
			case "AgentMessage":
				state.RecordReply(ReadCodexContent(item));
				break;
			case "CommandExecution":
				state.RecordStep(AgentToolKind.Command);
				break;
			case "FileChange":
				state.RecordStep(AgentToolKind.Editing, GetFileName(FirstChangedPath(GetField(item, "changes"))));
				break;
			case "Extension" when GetString(item, "kind").StartsWith("web", StringComparison.Ordinal):
				state.RecordStep(AgentToolKind.Web);
				break;
			case "Extension" or "McpToolCall":
				state.RecordStep(AgentToolKind.Other);
				break;
		}
	}

	private static string ReadCodexContent(JsonElement message)
	{
		if (!TryGetArray(message, "content", out var content))
			return "";

		var parts = new List<string>();
		foreach (var block in content.EnumerateArray())
		{
			string text = GetString(block, "text");
			if (text.Length > 0)
				parts.Add(text);
		}
		return string.Join(" ", parts);
	}

	private static string FirstChangedPath(JsonElement changes)
	{
		if (changes.ValueKind == JsonValueKind.Object)
		{
			foreach (var change in changes.EnumerateObject())
				return change.Name;
		}
		else if (changes.ValueKind == JsonValueKind.Array)
		{
			foreach (var change in changes.EnumerateArray())
			{
				string path = GetString(change, "path");
				if (path.Length > 0)
					return path;
			}
		}
		return "";
	}

	private static string FlattenText(string text, int maxLength)
	{
		var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(static line => line.TrimStart('#', '>', '-', '*', ' '))
			.Where(static line => line.Length > 0);
		string flattened = string.Join(" ", lines).Replace("**", "").Replace("`", "");
		return flattened.Length <= maxLength ? flattened : flattened[..(maxLength - 1)].TrimEnd() + "…";
	}

	internal sealed class AgentTranscriptReaderState
	{
		private string _title = "";
		private string _firstPrompt = "";
		private string _prompt = "";
		private string _reply = "";
		private int _todoDone;
		private int _todoTotal;
		private readonly List<string> _editedFiles = [];
		private readonly List<AgentStep> _steps = [];
		private int _commands;
		private int _reads;
		private int _searches;
		private int _webLookups;
		private int _other;

		public bool HasTitle => _title.Length > 0;
		public string Title => _title;
		public string FirstPrompt => _firstPrompt;
		public bool HasUserPrompt { get; private set; }

		public void SetTitle(string title)
		{
			if (!string.IsNullOrWhiteSpace(title))
				_title = FlattenText(title, MaxTitleLength);
		}

		public void StartTurn(string message)
		{
			string prompt = message.Trim();
			if (prompt.Length == 0 || prompt.StartsWith('<') || prompt.StartsWith("[Request interrupted", StringComparison.Ordinal))
				return;

			HasUserPrompt = true;
			if (_firstPrompt.Length == 0)
				_firstPrompt = FlattenText(prompt, MaxTitleLength);

			// Title, first prompt and the last reported todo progress belong to the session.
			_prompt = FlattenText(prompt, MaxPromptLength);
			_reply = "";
			_editedFiles.Clear();
			_steps.Clear();
			_commands = _reads = _searches = _webLookups = _other = 0;
		}

		public void RecordReply(string message)
		{
			if (!string.IsNullOrWhiteSpace(message))
				_reply = FlattenText(message, MaxReplyLength);
		}

		public void UpdateTodos(JsonElement todos)
		{
			_todoDone = todos.EnumerateArray().Count(static todo => GetString(todo, "status") == "completed");
			_todoTotal = todos.GetArrayLength();
		}

		public void RecordStep(AgentToolKind kind, string target = "")
		{
			_steps.Add(new AgentStep(kind, FlattenText(target, MaxStepTextLength)));
			if (_steps.Count > MaxSteps)
				_steps.RemoveAt(0);

			// Counters cover the entire turn, including steps no longer in the preview.
			switch (kind)
			{
				case AgentToolKind.Editing when target.Length > 0:
					if (!_editedFiles.Contains(target))
						_editedFiles.Add(target);
					break;
				case AgentToolKind.Command:
					_commands++;
					break;
				case AgentToolKind.Reading:
					_reads++;
					break;
				case AgentToolKind.Searching:
					_searches++;
					break;
				case AgentToolKind.Web:
					_webLookups++;
					break;
				default:
					_other++;
					break;
			}
		}

		public AgentSummary ToSummary()
		{
			var activity = new AgentActivityMetrics(Array.AsReadOnly(_editedFiles.ToArray()),
				_commands, _reads, _searches, _webLookups, _other);
			return new AgentSummary(_title, _prompt, _reply, activity, _firstPrompt,
				Array.AsReadOnly(_steps.ToArray()), _todoDone, _todoTotal);
		}
	}
}
