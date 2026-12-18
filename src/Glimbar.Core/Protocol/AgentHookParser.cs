using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Glimbar.Core.Agents;
using static Glimbar.Core.Agents.Activity.AgentMessageFields;

namespace Glimbar.Core.Protocol;

public static class AgentHookParser
{
	private const int MaxDetailLength = 60;
	private const int MaxPathLength = 260;

	private readonly record struct HookEvent(AgentSignalKind Kind, string Detail = "")
	{
		public AgentSignal ToSignal(AgentKind agent, string sessionId, string folder, int? pid, string transcript = "") =>
			new(agent, sessionId, folder, Kind, SummarizeDetail(Detail), pid, transcript);
	}

	public static AgentSignal? ParseHook(AgentKind agent, string payload, int? pid, string? eventName = null)
	{
		if (string.IsNullOrWhiteSpace(payload))
			return null;

		try
		{
			using var document = JsonDocument.Parse(payload);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return null;

			return agent switch
			{
				AgentKind.Claude => ParseClaudeSignal(root, pid),
				AgentKind.Codex => ParseCodexSignal(root, pid),
				AgentKind.Antigravity => ParseAntigravitySignal(root, pid),
				AgentKind.OhMyPi or AgentKind.DeepSeekHarness or AgentKind.OpenCode or AgentKind.ZCode or AgentKind.Pi or AgentKind.Kiki
					or AgentKind.Gemini or AgentKind.Copilot or AgentKind.QwenCode or AgentKind.KimiCode => ParseBridgeSignal(agent, root, pid, eventName),
				_ => null
			};
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static HookEvent? ReadSharedEvent(string eventName, JsonElement root) => eventName switch
	{
		"SessionStart" => new(AgentSignalKind.Start),
		"SessionEnd" => new(AgentSignalKind.End),
		"UserPromptSubmit" => new(AgentSignalKind.Prompt, "Thinking"),
		"PreToolUse" => new(AgentSignalKind.Tool, DescribeHookTool(root)),
		"PostToolUse" => new(AgentSignalKind.Tool),
		"PermissionRequest" => new(AgentSignalKind.Waiting, FormatAllowPrompt(GetString(root, "tool_name"))),
		"Stop" => new(AgentSignalKind.Done),
		_ => null
	};

	private static AgentSignal? ParseClaudeSignal(JsonElement root, int? pid)
	{
		string sessionId = GetString(root, "session_id");
		bool hasAgentId = GetString(root, "agent_id").Length > 0;
		string eventName = GetString(root, "hook_event_name");
		HookEvent? hook = eventName switch
		{
			"PermissionRequest" when hasAgentId => null,
			"PermissionDenied" or "ElicitationResult" => new(AgentSignalKind.Tool),
			"PostToolUseFailure" => new(IsTrue(root, "is_interrupt") ? AgentSignalKind.Idle : AgentSignalKind.Tool),
			"Elicitation" => new(AgentSignalKind.Waiting, "Has a question for you"),
			"Notification" => ReadClaudeNotification(root),
			"Stop" when TryGetArray(root, "background_tasks", out var tasks) && tasks.GetArrayLength() > 0 =>
				new(AgentSignalKind.Tool, "Background tasks"),
			"StopFailure" => new(AgentSignalKind.Error, DescribeClaudeStopFailure(GetString(root, "error"))),
			_ => ReadSharedEvent(eventName, root)
		};
		return hook?.ToSignal(AgentKind.Claude, sessionId, GetString(root, "cwd"), pid, GetString(root, "transcript_path"));
	}

	private static HookEvent? ReadClaudeNotification(JsonElement root) => GetString(root, "notification_type") switch
	{
		"permission_prompt" => new(AgentSignalKind.Waiting, DescribePermissionRequest(GetString(root, "message"))),
		"agent_needs_input" or "elicitation_dialog" or "elicitation_url_dialog" or "quota_auto_resume_stale" =>
			new(AgentSignalKind.Waiting, GetString(root, "message") is { Length: > 0 } message ? message : "Needs your input"),
		"quota_auto_resume_fired" or "elicitation_complete" or "elicitation_response" => new(AgentSignalKind.Tool),
		"quota_auto_resume_disabled" => new(AgentSignalKind.Error, "Out of quota"),
		_ => null
	};

	private static string DescribePermissionRequest(string message)
	{
		const string permissionPhrase = "permission to use ";
		int phraseIndex = message.IndexOf(permissionPhrase, StringComparison.OrdinalIgnoreCase);
		if (phraseIndex < 0)
			return message.Length == 0 ? "Wants your permission" : message;

		string requestedTool = message[(phraseIndex + permissionPhrase.Length)..].Trim().TrimEnd('.');
		return FormatAllowPrompt(requestedTool);
	}

	private static string FormatAllowPrompt(string toolName) =>
		toolName.Length > 0 ? $"Allow {toolName}?" : "Wants your permission";

	private static string DescribeClaudeStopFailure(string errorCode) => errorCode switch
	{
		"rate_limit" => "Hit a rate limit",
		"overloaded" => "The service is overloaded",
		"authentication_failed" => "Signed out",
		"billing_error" => "Billing problem",
		"" => "Stopped with an error",
		_ => $"Error: {errorCode.Replace('_', ' ')}"
	};

	private static AgentSignal? ParseCodexSignal(JsonElement root, int? pid)
	{
		string sessionId = GetString(root, "session_id");
		if (sessionId.Length == 0)
			sessionId = GetString(root, "thread-id");
		if (sessionId.Length == 0)
			sessionId = "codex";

		HookEvent? hook;
		if (GetString(root, "type") == "agent-turn-complete")
		{
			hook = new(AgentSignalKind.Done);
		}
		else
		{
			string eventName = GetString(root, "hook_event_name");
			hook = eventName == "Interrupt" ? new(AgentSignalKind.Idle) : ReadSharedEvent(eventName, root);
		}
		return hook?.ToSignal(AgentKind.Codex, sessionId, GetString(root, "cwd"), pid, GetString(root, "transcript_path"));
	}

	private static AgentSignal? ParseAntigravitySignal(JsonElement root, int? pid)
	{
		string conversationId = GetString(root, "conversationId");
		if (conversationId.Length == 0)
			return null;

		string workspace = "";
		if (TryGetArray(root, "workspacePaths", out var paths) && paths.GetArrayLength() > 0
			&& paths[0].ValueKind == JsonValueKind.String)
			workspace = paths[0].GetString() ?? "";

		var hook = ReadAntigravityEvent(root);
		return hook?.ToSignal(AgentKind.Antigravity, conversationId, workspace, pid, GetString(root, "transcriptPath"));
	}

	private static HookEvent? ReadAntigravityEvent(JsonElement root)
	{
		var toolCall = GetObject(root, "toolCall");
		if (toolCall.ValueKind == JsonValueKind.Object)
			return new(AgentSignalKind.Tool, DescribeAntigravityToolCall(toolCall));

		// These markers select the event by presence, even when their value is null.
		if (root.TryGetProperty("executionNum", out _) || root.TryGetProperty("terminationReason", out _))
		{
			string error = GetString(root, "error");
			if (error.Length > 0)
				return new(AgentSignalKind.Error, $"Error: {error}");
			return GetField(root, "fullyIdle").ValueKind == JsonValueKind.False
				? new(AgentSignalKind.Tool, "Background tasks")
				: new(AgentSignalKind.Done);
		}

		return root.TryGetProperty("invocationNum", out _) ? new(AgentSignalKind.Tool, "Thinking") : null;
	}

	private static AgentSignal? ParseBridgeSignal(AgentKind agent, JsonElement root, int? pid, string? fallbackEventName)
	{
		string sessionId = GetFirstString(root, "session_id", "sessionId", "thread_id", "threadId");
		if (sessionId.Length == 0)
			return null;
		string eventName = GetFirstString(root, "hook_event_name", "hookEventName", "event");
		if (eventName.Length == 0)
			eventName = fallbackEventName ?? "";
		string toolName = GetFirstString(root, "tool_name", "toolName");
		JsonElement toolInput = ReadBridgeToolInput(root);
		HookEvent? hook = eventName.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant() switch
		{
			"sessionstart" => new(AgentSignalKind.Start),
			"sessionend" => new(AgentSignalKind.End),
			"userpromptsubmit" => new(AgentSignalKind.Prompt, "Thinking"),
			"userpromptsubmitted" => new(AgentSignalKind.Prompt, "Thinking"),
			"turnstarted" => new(AgentSignalKind.Prompt, "Thinking"),
			"beforeagent" => new(AgentSignalKind.Prompt, "Thinking"),
			"pretooluse" => new(AgentSignalKind.Tool, DescribeSharedTool(toolName, toolInput)),
			"beforetool" => new(AgentSignalKind.Tool, DescribeSharedTool(toolName, toolInput)),
			"posttooluse" or "posttoolusefailure" => new(AgentSignalKind.Tool),
			"aftertool" => new(AgentSignalKind.Tool),
			"permissionrequest" => new(AgentSignalKind.Waiting, FormatAllowPrompt(toolName)),
			"permissionresult" or "permissiondenied" => new(AgentSignalKind.Tool),
			"inputrequested" => new(AgentSignalKind.Waiting, DescribeBridgeInput(GetFirstString(root, "detail", "title", "message"))),
			"working" => new(AgentSignalKind.Tool),
			"notification" => ReadBridgeNotification(agent, root),
			"stop" or "agentstop" or "afteragent" => new(AgentSignalKind.Done),
			"stopfailure" or "error" or "erroroccurred" => new(AgentSignalKind.Error, DescribeBridgeError(ReadBridgeError(root))),
			"interrupted" or "interrupt" or "idle" => new(AgentSignalKind.Idle),
			_ => null
		};
		return hook?.ToSignal(agent, sessionId, GetFirstString(root, "cwd", "workspace", "folder"), pid);
	}

	private static HookEvent? ReadBridgeNotification(AgentKind agent, JsonElement root)
	{
		string notificationType = GetFirstString(root, "notification_type", "notificationType");
		string message = GetFirstString(root, "message", "title");
		if (agent == AgentKind.Gemini && notificationType.Equals("ToolPermission", StringComparison.OrdinalIgnoreCase))
		{
			JsonElement details = GetObject(root, "details");
			string toolName = GetFirstString(root, "tool_name", "toolName");
			if (toolName.Length == 0 && details.ValueKind == JsonValueKind.Object)
				toolName = GetFirstString(details, "tool_name", "toolName");
			return new(AgentSignalKind.Waiting, toolName.Length > 0 ? FormatAllowPrompt(toolName) : DescribeBridgeInput(message));
		}
		if (agent == AgentKind.QwenCode)
		{
			if (notificationType == "permission_prompt")
				return new(AgentSignalKind.Waiting, DescribeBridgeInput(message));
			if (notificationType == "idle_prompt")
				return new(AgentSignalKind.Idle);
			return null;
		}
		if (agent == AgentKind.Copilot && notificationType is "permission_prompt" or "elicitation_dialog")
			return new(AgentSignalKind.Waiting, DescribeBridgeInput(message));
		return null;
	}

	private static JsonElement ReadBridgeToolInput(JsonElement root)
	{
		JsonElement input = GetFirstObject(root, "tool_input", "toolInput", "input");
		if (input.ValueKind == JsonValueKind.Object)
			return input;
		JsonElement toolArgs = GetField(root, "toolArgs");
		if (toolArgs.ValueKind == JsonValueKind.Object)
			return toolArgs;
		if (toolArgs.ValueKind == JsonValueKind.String
			&& toolArgs.GetString() is { Length: > 0 } raw
			&& !string.IsNullOrWhiteSpace(raw))
		{
			try
			{
				using var document = JsonDocument.Parse(raw);
				if (document.RootElement.ValueKind == JsonValueKind.Object)
					return document.RootElement.Clone();
			}
			catch (JsonException)
			{
			}
		}
		return default;
	}

	private static string ReadBridgeError(JsonElement root)
	{
		string detail = GetFirstString(root, "error_message", "error_details", "errorMessage", "errorDetails", "message");
		if (detail.Length > 0)
			return detail;
		JsonElement error = GetField(root, "error");
		if (error.ValueKind == JsonValueKind.String)
			return error.GetString() ?? "";
		return error.ValueKind == JsonValueKind.Object ? GetFirstString(error, "message", "name") : "";
	}

	private static string DescribeBridgeError(string error)
	{
		string normalized = error.ReplaceLineEndings(" ").Trim();
		return normalized.Length > 0 ? $"Error: {normalized}" : "Stopped with an error";
	}

	private static string DescribeBridgeInput(string detail)
	{
		string normalized = detail.ReplaceLineEndings(" ").Trim();
		return normalized.Length > 0 ? normalized : "Needs your input";
	}

	private static string GetFirstString(JsonElement root, params string[] names)
	{
		foreach (string name in names)
		{
			string value = GetString(root, name);
			if (value.Length > 0)
				return value;
		}
		return "";
	}

	private static JsonElement GetFirstObject(JsonElement root, params string[] names)
	{
		foreach (string name in names)
		{
			var value = GetObject(root, name);
			if (value.ValueKind == JsonValueKind.Object)
				return value;
		}
		return default;
	}

	private static string DescribeAntigravityToolCall(JsonElement toolCall)
	{
		string name = GetString(toolCall, "name");
		var args = GetObject(toolCall, "args");
		string absolutePath = GetString(args, "AbsolutePath");
		string fileName = GetFileName(absolutePath.Length > 0 ? absolutePath : GetString(args, "TargetFile"));
		return name switch
		{
			"run_command" or "send_command_input" => "Running a command",
			"grep_search" or "find_by_name" or "list_dir" or "codebase_search" => "Searching the code",
			"browser_subagent" or "read_url_content" or "search_web" => "Looking on the web",
			"view_file" or "view_file_outline" or "view_code_item" => DescribeRead(fileName),
			"write_to_file" or "replace_file_content" or "multi_replace_file_content" => DescribeEdit(fileName),
			_ => DescribeSharedTool(name, args)
		};
	}

	private static string DescribeHookTool(JsonElement root) =>
		DescribeSharedTool(GetString(root, "tool_name"), GetObject(root, "tool_input"));

	private static string DescribeSharedTool(string name, JsonElement input)
	{
		string fileName = GetToolFileName(input);
		return ClassifySharedTool(name) switch
		{
			AgentToolKind.Editing => DescribeEdit(fileName),
			AgentToolKind.Reading => DescribeRead(fileName),
			AgentToolKind.Command => "Running a command",
			AgentToolKind.Searching => "Searching the code",
			AgentToolKind.Web => "Looking on the web",
			AgentToolKind.Subagent => "Handing work to a subagent",
			AgentToolKind.Planning => "Planning",
			_ when name.Length == 0 => "Working",
			_ when name.StartsWith("mcp__", StringComparison.Ordinal) => $"Using {name.Split("__")[1]}",
			_ => $"Using {name}"
		};
	}

	private static string DescribeRead(string fileName) => fileName.Length > 0 ? $"Reading {fileName}" : "Reading files";
	private static string DescribeEdit(string fileName) => fileName.Length > 0 ? $"Editing {fileName}" : "Editing files";

	public static AgentSignal? ParseCustomSignal(string source, string payload, IReadOnlyDictionary<string, string> metadata, int? pid)
	{
		try
		{
			using var document = string.IsNullOrWhiteSpace(payload) ? null : JsonDocument.Parse(payload);
			var root = document?.RootElement ?? default;

			// A forwarded Claude hook takes precedence even if its event is unrecognized.
			if (GetString(root, "hook_event_name").Length > 0)
				return ParseForwardedHook(source, root, pid);

			AgentSignalKind? kind = ReadCustomField(root, metadata, "event").ToLowerInvariant() switch
			{
				"error" => AgentSignalKind.Error,
				"start" => AgentSignalKind.Start,
				"idle" => AgentSignalKind.Idle,
				"done" => AgentSignalKind.Done,
				"waiting" => AgentSignalKind.Waiting,
				"working" => AgentSignalKind.Tool,
				"thinking" => AgentSignalKind.Prompt,
				"end" => AgentSignalKind.End,
				_ => null
			};
			if (kind is null)
				return null;

			string detail = ReadCustomField(root, metadata, "detail");
			if (detail.Length == 0 && kind == AgentSignalKind.Prompt)
				detail = "Thinking";

			string session = SanitizeSessionId(ReadCustomField(root, metadata, "session"));
			string folder = SanitizeLabel(ReadCustomField(root, metadata, "cwd"));
			return new AgentSignal(AgentKind.Custom, $"{source}/{session}", folder, kind.Value,
				SummarizeDetail(detail), pid, label: source);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static AgentSignal? ParseForwardedHook(string source, JsonElement root, int? pid)
	{
		var signal = ParseClaudeSignal(root, pid);
		if (signal is null)
			return null;

		return signal with
		{
			Agent = AgentKind.Custom,
			SessionId = $"{source}/{SanitizeSessionId(signal.SessionId)}",
			Folder = SanitizeLabel(signal.Folder),
			Transcript = SanitizeTranscriptPath(signal.Transcript),
			Label = source
		};
	}

	private static string ReadCustomField(JsonElement root, IReadOnlyDictionary<string, string> metadata, string name)
	{
		string value = GetString(root, name);
		if (value.Length > 0)
			return value;
		return metadata.TryGetValue(name, out string? fallback) ? fallback : "";
	}

	private static string SanitizeSessionId(string sessionId)
	{
		string sanitized = RemoveInvisibleCharacters(sessionId).Trim();
		return sanitized.Length == 0 ? "main" : sanitized[..Math.Min(sanitized.Length, MaxPathLength)];
	}

	private static string SanitizeLabel(string label) =>
		label.Length <= MaxPathLength && !label.Any(IsInvisibleChar) ? label.Trim() : "";

	private static string SanitizeTranscriptPath(string transcriptPath)
	{
		if (transcriptPath.Length is 0 or > MaxPathLength || transcriptPath.Any(IsInvisibleChar)
			|| !Path.IsPathFullyQualified(transcriptPath) || !transcriptPath.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
			return "";
		return transcriptPath;
	}

	private static string SummarizeDetail(string detail)
	{
		string summary = RemoveInvisibleCharacters(detail.ReplaceLineEndings(" ")).Trim();
		return summary.Length <= MaxDetailLength ? summary : summary[..(MaxDetailLength - 1)] + "…";
	}

	private static string RemoveInvisibleCharacters(string text) =>
		new(text.Where(static character => !IsInvisibleChar(character)).ToArray());

	private static bool IsInvisibleChar(char value) =>
		char.IsControl(value) || char.GetUnicodeCategory(value) == UnicodeCategory.Format;
}
