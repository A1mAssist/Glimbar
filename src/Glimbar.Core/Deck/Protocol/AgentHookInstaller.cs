using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public static class AgentHookInstaller
{
	public static readonly IReadOnlyList<(string Event, string? Matcher)> ClaudeHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
	{
		("UserPromptSubmit", null),
		("PreToolUse", "*"),
		("PostToolUse", "*"),
		("PostToolUseFailure", "*"),
		("PermissionRequest", "*"),
		("PermissionDenied", "*"),
		("Notification", null),
		("Elicitation", null),
		("ElicitationResult", null),
		("Stop", null),
		("StopFailure", null),
		("SessionEnd", null)
	});

	public static readonly IReadOnlyList<(string Event, string? Matcher)> CodexHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
	{
		("UserPromptSubmit", null),
		("PreToolUse", "*"),
		("PostToolUse", "*"),
		("PermissionRequest", "*"),
		("Stop", null),
		("Interrupt", null),
		("SessionEnd", null)
	});

	public static readonly IReadOnlyList<string> AntigravityEventNames = Array.AsReadOnly<string>(new string[7]
	{
		"on_session_start",
		"pre_llm_call",
		"pre_tool_call",
		"on_human_input_request",
		"on_human_input_resolved",
		"on_session_end",
		"agent_loop_stopped"
	});

	private static readonly JsonDocumentOptions _jsonOptions = new JsonDocumentOptions
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		AllowDuplicateProperties = false
	};

	public const string AntigravityHookKey = "glimbar";

	private const string AgentHost = "http://127.0.0.1:";

	public static string BuildAgentUrl(int port, AgentKind agent)
	{
		return $"{AgentHost}{port}/agent?source={GetAgentKey(agent)}";
	}

	// Only a candidate port. Callers must compare the entire entry with the generated template.
	internal static bool TryReadPort(string value, out int port)
	{
		port = 0;
		int host = value.IndexOf(AgentHost, StringComparison.Ordinal);
		if (host < 0)
			return false;
		ReadOnlySpan<char> address = value.AsSpan(host + AgentHost.Length);
		int slash = address.IndexOf('/');
		return slash is > 0 and <= 5 && int.TryParse(address[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out port)
			&& port is > 0 and <= 65535;
	}

	public static string GetAgentKey(AgentKind agent)
	{
		return agent switch
		{
			AgentKind.Claude => "claude",
			AgentKind.Codex => "codex",
			AgentKind.Antigravity => "antigravity",
			AgentKind.Custom => "custom",
			_ => "hermes",
		};
	}

	private static string SerializeJson(JsonObject root, string originalText)
	{
		string text = (originalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
		JsonSerializerOptions options = new JsonSerializerOptions
		{
			WriteIndented = true,
			NewLine = text,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
		};
		string text2 = root.ToJsonString(options);
		if (originalText.Length != 0 && !originalText.EndsWith('\n'))
		{
			return text2;
		}
		return text2 + text;
	}

	public static bool HasJsonComments(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		try
		{
			Utf8JsonReader utf8JsonReader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
			{
				CommentHandling = JsonCommentHandling.Allow,
				AllowTrailingCommas = true
			});
			while (utf8JsonReader.Read())
			{
				if (utf8JsonReader.TokenType == JsonTokenType.Comment)
				{
					return true;
				}
			}
			return false;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static string? AddClaudeHooks(string configText, int port) => EditJson(configText, AgentKind.Claude, port);
	public static string? AddCodexHooks(string configText, int port) => EditJson(configText, AgentKind.Codex, port);
	public static string? AddAntigravityHooks(string text, int port) => EditJson(text, AgentKind.Antigravity, port);
	public static string? RemoveClaudeHooks(string text) => EditJson(text, AgentKind.Claude, null);
	public static string? RemoveCodexHooks(string text) => EditJson(text, AgentKind.Codex, null);
	public static string? RemoveAntigravityBlock(string text) => EditJson(text, AgentKind.Antigravity, null);
	public static bool HasClaudeHooks(string text) => HasHooks(text, AgentKind.Claude);
	public static bool HasCodexHooks(string text) => HasHooks(text, AgentKind.Codex);
	public static bool HasAntigravityBlock(string text) => HasHooks(text, AgentKind.Antigravity);

	public static string BuildCodexCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.Codex) + "\"";
	}

	public static string BuildAntigravityCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.Antigravity) + "\"";
	}

	private static JsonObject CreateHook(AgentKind agent, int port)
	{
		if (agent == AgentKind.Claude)
			return new JsonObject { ["type"] = "http", ["url"] = BuildAgentUrl(port, agent), ["timeout"] = 3 };
		string command = agent == AgentKind.Codex ? BuildCodexCommand(port) : BuildAntigravityCommand(port);
		return new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = 3 };
	}

	private static JsonObject CreateAntigravityBlock(int port)
	{
		return new JsonObject
		{
			["PreInvocation"] = new JsonArray(CreateHook(AgentKind.Antigravity, port)),
			["PostToolUse"] = new JsonArray(new JsonObject
			{
				["matcher"] = "*",
				["hooks"] = new JsonArray(CreateHook(AgentKind.Antigravity, port))
			}),
			["Stop"] = new JsonArray(CreateHook(AgentKind.Antigravity, port))
		};
	}

	private static bool IsGeneratedHook(JsonNode? node, AgentKind agent, out int port)
	{
		port = 0;
		string field = agent == AgentKind.Claude ? "url" : "command";
		return node is JsonObject hook && hook[field] is JsonValue target && target.TryGetValue<string>(out var value)
			&& TryReadPort(value, out port) && HasIntegerTimeout(hook)
			&& JsonNode.DeepEquals(hook, CreateHook(agent, port));
	}

	// DeepEquals alone treats 3.0 and 3 as the same number.
	private static bool HasIntegerTimeout(JsonNode hook) => hook["timeout"] is JsonValue timeout && timeout.TryGetValue<int>(out _);

	private static bool IsGeneratedBlock(JsonNode? node)
	{
		return node is JsonObject block && block["PreInvocation"] is JsonArray { Count: 1 } first
			&& IsGeneratedHook(first[0], AgentKind.Antigravity, out int port)
			&& JsonNode.DeepEquals(block, CreateAntigravityBlock(port))
			&& HasIntegerTimeout(block["PostToolUse"]![0]!["hooks"]![0]!) && HasIntegerTimeout(block["Stop"]![0]!);
	}

	private static IReadOnlyList<(string Event, string? Matcher)> EventsFor(AgentKind agent) =>
		agent == AgentKind.Claude ? ClaudeHookEvents : CodexHookEvents;

	private static bool MatchesGroup(JsonObject group, string? matcher) => matcher == null
		? group.Count == 1
		: group.Count == 2 && group["matcher"] is JsonValue value && value.TryGetValue<string>(out var name) && name == matcher;

	private static bool PruneHooks(JsonObject root, AgentKind agent)
	{
		if (agent == AgentKind.Antigravity)
			return IsGeneratedBlock(root[AntigravityHookKey]) && root.Remove(AntigravityHookKey);
		if (root["hooks"] is not JsonObject events)
			return false;

		bool changed = false;
		foreach (var (name, matcher) in EventsFor(agent))
		{
			if (events[name] is not JsonArray { Count: > 0 } groups)
				continue;
			for (int i = groups.Count - 1; i >= 0; --i)
			{
				if (groups[i] is not JsonObject group || !MatchesGroup(group, matcher)
					|| group["hooks"] is not JsonArray { Count: > 0 } hooks)
					continue;
				for (int j = hooks.Count - 1; j >= 0; --j)
				{
					if (!IsGeneratedHook(hooks[j], agent, out _))
						continue;
					hooks.RemoveAt(j);
					changed = true;
				}
				if (hooks.Count == 0)
					groups.RemoveAt(i);
			}
			if (groups.Count == 0)
				events.Remove(name);
		}
		if (changed && events.Count == 0)
			root.Remove("hooks");
		return changed;
	}

	private static bool AddHooks(JsonObject root, AgentKind agent, int port)
	{
		if (agent == AgentKind.Antigravity)
		{
			if (root.ContainsKey(AntigravityHookKey))
				return false;
			root.Add(AntigravityHookKey, CreateAntigravityBlock(port));
			return true;
		}
		var events = (JsonObject)(root["hooks"] ??= new JsonObject());
		bool added = false;
		foreach (var (name, matcher) in EventsFor(agent))
		{
			// After populating an explicit [] we could no longer tell it from a newly
			// created event on disconnect. Leave that user's empty slot untouched.
			if (events[name] is JsonArray { Count: 0 })
				continue;
			var groups = (JsonArray)(events[name] ??= new JsonArray());
			var group = new JsonObject();
			if (matcher != null)
				group.Add("matcher", matcher);
			group.Add("hooks", new JsonArray(CreateHook(agent, port)));
			groups.Add(group);
			added = true;
		}
		return added;
	}

	private static JsonObject? ParseJson(string text, AgentKind agent)
	{
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
		if (root == null || agent == AgentKind.Antigravity || !root.ContainsKey("hooks"))
			return root;
		if (root["hooks"] is not JsonObject events)
			return null;
		foreach (var (name, _) in EventsFor(agent))
		{
			if (events.TryGetPropertyValue(name, out var value) && value is not JsonArray)
				return null;
		}
		return root;
	}

	// JsonNode can discover malformed escapes lazily. Invalid UTF-16 is reported
	// by the string overload of Parse as a wrapped encoding exception.
	private static bool IsJsonInputError(Exception error) => error is JsonException or InvalidOperationException
		or ArgumentException { InnerException: EncoderFallbackException };

	private static bool HasHooks(string text, AgentKind agent)
	{
		try
		{
			return ParseJson(text, agent) is { } root && PruneHooks(root, agent);
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	private static string? EditJson(string text, AgentKind agent, int? port)
	{
		try
		{
			var root = ParseJson(text, agent);
			if (root == null)
				return port == null ? text : null;
			if (!PruneHooks(root, agent) && port == null)
				return text;
			if (HasJsonComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddHooks(root, agent, number))
				return null;
			string updated = SerializeJson(root, text);
			return JsonNode.DeepEquals(root, ParseJson(updated, agent)) ? updated : null;
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return port == null ? text : null;
		}
	}

	// The public names predate the split between Antigravity JSON and Hermes YAML.
	public static string? UpsertAntigravityConfig(string text, int port) => HermesConfigEditor.Edit(text, port);
	public static string RemoveAntigravityConfig(string text) => HermesConfigEditor.Edit(text, null) ?? text;
	public static bool HasAntigravityConfig(string text) => HermesConfigEditor.Contains(text);
}
