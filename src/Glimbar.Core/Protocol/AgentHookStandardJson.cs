using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookStandardJson
{
	internal const string AntigravityHookKey = "glimbar";

	internal static readonly IReadOnlyList<(string Event, string? Matcher)> ClaudeHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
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

	internal static readonly IReadOnlyList<(string Event, string? Matcher)> CodexHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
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

	internal static string? Edit(string text, AgentKind agent, int? port) => EditJson(text, agent, port);

	internal static bool Contains(string text, AgentKind agent) => HasHooks(text, agent);

	private static JsonObject CreateHook(AgentKind agent, int port)
	{
		if (agent == AgentKind.Claude)
			return new JsonObject { ["type"] = "http", ["url"] = AgentHookCommands.BuildAgentUrl(port, agent), ["timeout"] = 3 };
		if (agent == AgentKind.Gemini)
		{
			return new JsonObject
			{
				["name"] = "glimbar",
				["type"] = "command",
				["command"] = AgentHookCommands.BuildGeminiCommand(port),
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
		string command = agent == AgentKind.Codex ? AgentHookCommands.BuildCodexCommand(port) : AgentHookCommands.BuildAntigravityCommand(port);
		return new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = 3 };
	}

	private static JsonObject CreateLegacyCodexHook(int port)
	{
		return new JsonObject { ["type"] = "command", ["command"] = AgentHookCommands.BuildLegacyCodexCommand(port), ["timeout"] = 3 };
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
		if (value == null || !AgentHookCommands.TryReadPort(value, out port) || !HasIntegerTimeout(hook))
			return false;
		return JsonNode.DeepEquals(hook, CreateHook(agent, port))
			|| (agent == AgentKind.Codex && JsonNode.DeepEquals(hook, CreateLegacyCodexHook(port)));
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
		var root = JsonNode.Parse(text, documentOptions: AgentHookJson.Options) as JsonObject;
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

	private static bool HasHooks(string text, AgentKind agent)
	{
		try
		{
			return ParseJson(text, agent) is { } root && PruneHooks(root, agent);
		}
		catch (Exception error) when (AgentHookJson.IsInputError(error))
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
			if (AgentHookJson.HasComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddHooks(root, agent, number))
				return null;
			string updated = AgentHookJson.Serialize(root, text);
			return JsonNode.DeepEquals(root, ParseJson(updated, agent)) ? updated : null;
		}
		catch (Exception error) when (AgentHookJson.IsInputError(error))
		{
			return port == null ? text : null;
		}
	}
}
