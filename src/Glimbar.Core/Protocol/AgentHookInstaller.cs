using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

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

	private static readonly (string Event, string? Matcher)[] GeminiHookEvents =
	[
		("SessionStart", null),
		("BeforeAgent", null),
		("BeforeTool", null),
		("Notification", null),
		("AfterAgent", null),
		("SessionEnd", null)
	];

	private static readonly (string Event, string? Matcher)[] QwenHookEvents =
	[
		("SessionStart", null),
		("UserPromptSubmit", null),
		("PreToolUse", null),
		("PostToolUse", null),
		("PostToolUseFailure", null),
		("PermissionRequest", null),
		("Notification", null),
		("Stop", null),
		("StopFailure", null),
		("SessionEnd", null)
	];

	private static readonly string[] CopilotHookEvents =
	[
		"sessionStart",
		"sessionEnd",
		"userPromptSubmitted",
		"preToolUse",
		"postToolUse",
		"postToolUseFailure",
		"permissionRequest",
		"notification",
		"agentStop",
		"errorOccurred"
	];

	private static readonly string[] ZCodeHookEvents =
	[
		"SessionStart",
		"UserPromptSubmit",
		"PreToolUse",
		"PermissionRequest",
		"PostToolUse",
		"PostToolUseFailure",
		"Stop"
	];

	private static readonly JsonDocumentOptions _jsonOptions = new JsonDocumentOptions
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		AllowDuplicateProperties = false
	};

	public const string AntigravityHookKey = "glimbar";

	private const string DeepSeekBeginMarker = "# glimbar:deepseek:begin";
	private const string DeepSeekEndMarker = "# glimbar:deepseek:end";

	public static string BuildAgentUrl(int port, AgentKind agent) => AgentHookCommands.BuildAgentUrl(port, agent);

	// Only a candidate port. Callers must compare the entire entry with the generated template.
	internal static bool TryReadPort(string value, out int port) => AgentHookCommands.TryReadPort(value, out port);

	public static string GetAgentKey(AgentKind agent) => AgentHookCommands.GetAgentKey(agent);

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
	public static string? AddGeminiHooks(string text, int port) => EditJson(text, AgentKind.Gemini, port);
	public static string? AddQwenHooks(string text, int port) => EditJson(text, AgentKind.QwenCode, port);
	public static string? RemoveClaudeHooks(string text) => EditJson(text, AgentKind.Claude, null);
	public static string? RemoveCodexHooks(string text) => EditJson(text, AgentKind.Codex, null);
	public static string? RemoveAntigravityBlock(string text) => EditJson(text, AgentKind.Antigravity, null);
	public static string? RemoveGeminiHooks(string text) => EditJson(text, AgentKind.Gemini, null);
	public static string? RemoveQwenHooks(string text) => EditJson(text, AgentKind.QwenCode, null);
	public static bool HasClaudeHooks(string text) => HasHooks(text, AgentKind.Claude);
	public static bool HasCodexHooks(string text) => HasHooks(text, AgentKind.Codex);
	public static bool HasAntigravityBlock(string text) => HasHooks(text, AgentKind.Antigravity);
	public static bool HasGeminiHooks(string text) => HasHooks(text, AgentKind.Gemini);
	public static bool HasQwenHooks(string text) => HasHooks(text, AgentKind.QwenCode);
	public static string? AddZCodeHooks(string text, int port) => EditZCodeJson(text, port);
	public static string? RemoveZCodeHooks(string text) => EditZCodeJson(text, null);
	public static bool HasZCodeHooks(string text) => HasZCodeHooksCore(text);

	public static string BuildCodexCommand(int port) => AgentHookCommands.BuildCodexCommand(port);

	public static string BuildAntigravityCommand(int port) => AgentHookCommands.BuildAntigravityCommand(port);

	public static string BuildZCodeCommand(int port) => AgentHookCommands.BuildZCodeCommand(port);

	public static string BuildGeminiCommand(int port) => AgentHookCommands.BuildGeminiCommand(port);

	public static string BuildKikiCommand(int port) => AgentHookCommands.BuildSilentAgentCommand(port, AgentKind.Kiki);

	public static string? AddKikiHooks(string text, int port) => AgentHookToml.AddKikiHooks(text, port);

	public static string? RemoveKikiHooks(string text) => AgentHookToml.RemoveKikiHooks(text);

	public static bool HasKikiHooks(string text) => AgentHookToml.HasKikiHooks(text);

	public static string? AddKimiCodeHooks(string text, int port) => AgentHookToml.AddKimiCodeHooks(text, port);

	public static string? RemoveKimiCodeHooks(string text) => AgentHookToml.RemoveKimiCodeHooks(text);

	public static bool HasKimiCodeHooks(string text) => AgentHookToml.HasKimiCodeHooks(text);

	private static JsonObject CreateCopilotHook(int port, string eventName)
	{
		return new JsonObject
		{
			["type"] = "command",
			["exec"] = "cmd.exe",
			["args"] = new JsonArray("/d", "/s", "/c", AgentHookCommands.BuildCmdAgentCommand(port, AgentKind.Copilot, "&event=" + eventName)),
			["timeoutSec"] = 5
		};
	}

	private static bool IsGeneratedCopilotHook(JsonNode? node, string eventName, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["args"] is JsonArray { Count: 4 } args
			&& args[3] is JsonValue commandNode && commandNode.TryGetValue<string>(out string? command)
			&& TryReadPort(command, out port)
			&& hook["timeoutSec"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateCopilotHook(port, eventName));
	}

	public static string BuildCopilotHooks(int port)
	{
		var root = new JsonObject { ["version"] = 1 };
		var hooks = new JsonObject();
		root.Add("hooks", hooks);
		foreach (string eventName in CopilotHookEvents)
		{
			hooks.Add(eventName, new JsonArray(CreateCopilotHook(port, eventName)));
		}
		return SerializeJson(root, "\n");
	}

	public static bool HasCopilotHooks(string text)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(text))
				return false;
			var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
			if (root == null
				|| root["version"] is not JsonValue versionNode || !versionNode.TryGetValue<int>(out int version) || version != 1
				|| root["hooks"] is not JsonObject hooks || hooks.Count != CopilotHookEvents.Length)
				return false;
			int? port = null;
			foreach (string eventName in CopilotHookEvents)
			{
				if (hooks[eventName] is not JsonArray { Count: 1 } entries
					|| !IsGeneratedCopilotHook(entries[0], eventName, out int eventPort)
					|| (port.HasValue && port.Value != eventPort))
					return false;
				port = eventPort;
			}
			return port.HasValue
				&& JsonNode.DeepEquals(root, JsonNode.Parse(BuildCopilotHooks(port.Value), documentOptions: _jsonOptions));
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	public static string BuildOhMyPiBridge(int port) => AgentHookBridges.BuildOhMyPiBridge(port);

	public static string BuildPiBridge(int port) => AgentHookBridges.BuildPiBridge(port);

	public static string BuildDeepSeekBridge(int port) => AgentHookBridges.BuildDeepSeekBridge(port);

	public static string BuildOpenCodeBridge(int port) => AgentHookBridges.BuildOpenCodeBridge(port);

	public static bool IsManagedBridge(string text, AgentKind agent) => AgentHookBridges.IsManagedBridge(text, agent);

	public static string? AddDeepSeekPlugin(string text, string pluginUrl, int port)
	{
		if (string.IsNullOrWhiteSpace(pluginUrl) || pluginUrl.IndexOfAny(['\r', '\n', '\0']) >= 0 || port is <= 0 or > 65535)
			return null;
		string? existing = RemoveDeepSeekBlock(text);
		if (existing == null)
			return null;
		string newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		string block = BuildDeepSeekBlock(pluginUrl, port, newline);
		if (TryFindEmptyYamlSequence(existing, out int tokenIndex))
		{
			return existing[..tokenIndex] + block + existing[(tokenIndex + 2)..];
		}
		if (!IsEmptyOrYamlSequence(existing))
			return null;
		if (existing.Length == 0)
			return block;
		string separator = existing.EndsWith('\n') ? "" : newline;
		return existing + separator + block;
	}

	public static string? RemoveDeepSeekPlugin(string text) => RemoveDeepSeekBlock(text);

	public static bool HasDeepSeekPlugin(string text)
	{
		return TryLocateDeepSeekBlock(text, out _, out _, out _);
	}

	private static JsonObject CreateHook(AgentKind agent, int port)
	{
		if (agent == AgentKind.Claude)
			return new JsonObject { ["type"] = "http", ["url"] = BuildAgentUrl(port, agent), ["timeout"] = 3 };
		if (agent == AgentKind.Gemini)
		{
			return new JsonObject
			{
				["name"] = "glimbar",
				["type"] = "command",
				["command"] = BuildGeminiCommand(port),
				["timeout"] = 5000
			};
		}
		if (agent == AgentKind.QwenCode)
		{
			return new JsonObject
			{
				["name"] = "glimbar",
				["type"] = "command",
				["command"] = "cmd.exe",
				["args"] = new JsonArray("/d", "/s", "/c", AgentHookCommands.BuildCmdAgentCommand(port, agent)),
				["timeout"] = 3
			};
		}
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
		if (node is not JsonObject hook)
			return false;
		string? value;
		if (agent == AgentKind.QwenCode)
		{
			if (hook["args"] is not JsonArray { Count: 4 } args || args[3] is not JsonValue arg)
				return false;
			arg.TryGetValue(out value);
		}
		else
		{
			string field = agent == AgentKind.Claude ? "url" : "command";
			if (hook[field] is not JsonValue target || !target.TryGetValue(out value))
				return false;
		}
		return value != null && TryReadPort(value, out port) && HasIntegerTimeout(hook)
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

	private static IReadOnlyList<(string Event, string? Matcher)> EventsFor(AgentKind agent) => agent switch
	{
		AgentKind.Claude => ClaudeHookEvents,
		AgentKind.Gemini => GeminiHookEvents,
		AgentKind.QwenCode => QwenHookEvents,
		_ => CodexHookEvents
	};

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

	private static JsonObject CreateZCodeHook(int port)
	{
		return new JsonObject
		{
			["type"] = "command",
			["command"] = BuildZCodeCommand(port),
			["timeoutMs"] = 3000
		};
	}

	private static bool IsGeneratedZCodeHook(JsonNode? node, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["type"] is JsonValue type && type.TryGetValue<string>(out var kind) && kind == "command"
			&& hook["command"] is JsonValue command && command.TryGetValue<string>(out var value)
			&& TryReadPort(value, out port)
			&& hook["timeoutMs"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateZCodeHook(port));
	}

	private static JsonObject? ParseZCodeJson(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
		if (root == null)
			return null;
		if (!root.TryGetPropertyValue("hooks", out var hooksNode))
			return root;
		if (hooksNode is not JsonObject hooks)
			return null;
		if (hooks.TryGetPropertyValue("enabled", out var enabledNode)
			&& (enabledNode is not JsonValue enabled || !enabled.TryGetValue<bool>(out _)))
			return null;
		if (!hooks.TryGetPropertyValue("events", out var eventsNode))
			return root;
		if (eventsNode is not JsonObject events)
			return null;
		foreach (string name in ZCodeHookEvents)
		{
			if (events.TryGetPropertyValue(name, out var groups) && groups is not JsonArray)
				return null;
		}
		return root;
	}

	private static bool PruneZCodeHooks(JsonObject root)
	{
		if (root["hooks"] is not JsonObject hooks || hooks["events"] is not JsonObject events)
			return false;
		bool changed = false;
		foreach (string name in ZCodeHookEvents)
		{
			if (events[name] is not JsonArray { Count: > 0 } groups)
				continue;
			for (int i = groups.Count - 1; i >= 0; --i)
			{
				if (groups[i] is not JsonObject group || group["hooks"] is not JsonArray { Count: > 0 } entries)
					continue;
				for (int j = entries.Count - 1; j >= 0; --j)
				{
					if (!IsGeneratedZCodeHook(entries[j], out _))
						continue;
					entries.RemoveAt(j);
					changed = true;
				}
				if (entries.Count == 0)
					groups.RemoveAt(i);
			}
			if (groups.Count == 0)
				events.Remove(name);
		}
		if (changed && events.Count == 0)
			hooks.Remove("events");
		if (changed && hooks.Count == 1 && hooks["enabled"] is not null)
			root.Remove("hooks");
		return changed;
	}

	private static bool AddZCodeHooksToRoot(JsonObject root, int port)
	{
		JsonObject hooks;
		if (root.TryGetPropertyValue("hooks", out var existingHooks))
		{
			if (existingHooks is not JsonObject typedHooks)
				return false;
			hooks = typedHooks;
		}
		else
		{
			hooks = new JsonObject();
			root.Add("hooks", hooks);
		}
		if (hooks["enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out bool isEnabled) && !isEnabled)
			return false;
		hooks["enabled"] = true;
		JsonObject events;
		if (hooks.TryGetPropertyValue("events", out var existingEvents))
		{
			if (existingEvents is not JsonObject typedEvents)
				return false;
			events = typedEvents;
		}
		else
		{
			events = new JsonObject();
			hooks.Add("events", events);
		}
		bool added = false;
		foreach (string name in ZCodeHookEvents)
		{
			if (events[name] is JsonArray { Count: 0 })
				continue;
			JsonArray groups;
			if (events.TryGetPropertyValue(name, out var existingGroups))
			{
				if (existingGroups is not JsonArray typedGroups)
					return false;
				groups = typedGroups;
			}
			else
			{
				groups = new JsonArray();
				events.Add(name, groups);
			}
			groups.Add(new JsonObject { ["hooks"] = new JsonArray(CreateZCodeHook(port)) });
			added = true;
		}
		return added;
	}

	private static bool HasZCodeHooksCore(string text)
	{
		try
		{
			return ParseZCodeJson(text) is { } root && PruneZCodeHooks(root);
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	private static string? EditZCodeJson(string text, int? port)
	{
		try
		{
			var root = ParseZCodeJson(text);
			if (root == null)
				return port == null ? text : null;
			if (!PruneZCodeHooks(root) && port == null)
				return text;
			if (HasJsonComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddZCodeHooksToRoot(root, number))
				return null;
			string updated = SerializeJson(root, text);
			return JsonNode.DeepEquals(root, ParseZCodeJson(updated)) ? updated : null;
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return port == null ? text : null;
		}
	}

	private static string BuildDeepSeekBlock(string pluginUrl, int port, string newline)
	{
		string quotedPath = "'" + pluginUrl.Replace("'", "''", StringComparison.Ordinal) + "'";
		string quotedUrl = "'" + BuildAgentUrl(port, AgentKind.DeepSeekHarness).Replace("'", "''", StringComparison.Ordinal) + "'";
		return DeepSeekBeginMarker + newline
			+ "- insert:" + newline
			+ "    - id: glimbar-agent" + newline
			+ "      name: " + quotedPath + newline
			+ "      config:" + newline
			+ "        url: " + quotedUrl + newline
			+ DeepSeekEndMarker + newline;
	}

	private static string? RemoveDeepSeekBlock(string text)
	{
		List<(int Start, int EndExclusive)>? begins = AgentHookText.FindMarkerLines(text, DeepSeekBeginMarker);
		List<(int Start, int EndExclusive)>? ends = AgentHookText.FindMarkerLines(text, DeepSeekEndMarker);
		if (begins == null || ends == null)
			return null;
		if (begins.Count == 0 && ends.Count == 0)
			return text;
		if (!TryLocateDeepSeekBlock(text, out int begin, out int end, out _))
			return null;
		return text.Remove(begin, end - begin);
	}

	private static bool TryLocateDeepSeekBlock(string text, out int begin, out int end, out string block)
	{
		begin = 0;
		end = 0;
		block = "";
		List<(int Start, int EndExclusive)>? begins = AgentHookText.FindMarkerLines(text, DeepSeekBeginMarker);
		List<(int Start, int EndExclusive)>? ends = AgentHookText.FindMarkerLines(text, DeepSeekEndMarker);
		if (begins == null || ends == null || begins.Count != 1 || ends.Count != 1 || begins[0].Start >= ends[0].Start)
			return false;
		begin = begins[0].Start;
		end = ends[0].EndExclusive;
		block = text[begin..end];
		string normalized = block.Replace("\r\n", "\n", StringComparison.Ordinal);
		return normalized.StartsWith(DeepSeekBeginMarker + "\n", StringComparison.Ordinal)
			&& normalized.TrimEnd().EndsWith(DeepSeekEndMarker, StringComparison.Ordinal)
			&& normalized.Contains("\n- insert:\n", StringComparison.Ordinal)
			&& normalized.Contains("\n    - id: glimbar-agent\n", StringComparison.Ordinal)
			&& normalized.Contains("\n      name: '", StringComparison.Ordinal)
			&& normalized.Contains("\n      config:\n", StringComparison.Ordinal)
			&& normalized.Contains("\n        url: 'http://127.0.0.1:", StringComparison.Ordinal);
	}

	private static bool IsEmptyOrYamlSequence(string text)
	{
		bool sawItem = false;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r').TrimStart('\uFEFF');
			if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
				continue;
			if (line[0] == '\t' || (line[0] == ' ' && !sawItem))
				return false;
			if (line[0] == ' ')
				continue;
			if (line[0] != '-')
				return false;
			if (line.Length > 1 && (line[1] == '\t' || (!char.IsWhiteSpace(line[1]) && line[1] != '#')))
				return false;
			sawItem = true;
		}
		return true;
	}

	private static bool TryFindEmptyYamlSequence(string text, out int tokenIndex)
	{
		tokenIndex = -1;
		int offset = 0;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r');
			int lineStart = offset == 0 && line.StartsWith('\uFEFF') ? offset + 1 : offset;
			string trimmed = line.TrimStart('\uFEFF').Trim();
			if (trimmed.Length == 0 || trimmed.StartsWith('#'))
			{
				offset += rawLine.Length + 1;
				continue;
			}
			if (trimmed != "[]" || tokenIndex >= 0)
				return false;
			tokenIndex = line.IndexOf("[]", StringComparison.Ordinal) + lineStart;
			offset += rawLine.Length + 1;
		}
		return tokenIndex >= 0;
	}
}
