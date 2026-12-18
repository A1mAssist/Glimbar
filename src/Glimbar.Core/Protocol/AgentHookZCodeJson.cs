using System;
using System.Text.Json.Nodes;

namespace Glimbar.Core.Protocol;

internal static class AgentHookZCodeJson
{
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

	internal static string? AddHooks(string text, int port) => EditJson(text, port);

	internal static string? RemoveHooks(string text) => EditJson(text, null);

	internal static bool HasHooks(string text)
	{
		try
		{
			return ParseJson(text) is { } root && PruneHooks(root);
		}
		catch (Exception error) when (AgentHookJson.IsInputError(error))
		{
			return false;
		}
	}

	private static JsonObject CreateHook(int port)
	{
		return new JsonObject
		{
			["type"] = "command",
			["command"] = AgentHookCommands.BuildZCodeCommand(port),
			["timeoutMs"] = 3000
		};
	}

	private static bool IsGeneratedHook(JsonNode? node, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["type"] is JsonValue type && type.TryGetValue<string>(out var kind) && kind == "command"
			&& hook["command"] is JsonValue command && command.TryGetValue<string>(out var value)
			&& AgentHookCommands.TryReadPort(value, out port)
			&& hook["timeoutMs"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateHook(port));
	}

	private static JsonObject? ParseJson(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		var root = JsonNode.Parse(text, documentOptions: AgentHookJson.Options) as JsonObject;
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

	private static bool PruneHooks(JsonObject root)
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
					if (!IsGeneratedHook(entries[j], out _))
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

	private static bool AddHooksToRoot(JsonObject root, int port)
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
			groups.Add(new JsonObject { ["hooks"] = new JsonArray(CreateHook(port)) });
			added = true;
		}
		return added;
	}

	private static string? EditJson(string text, int? port)
	{
		try
		{
			var root = ParseJson(text);
			if (root == null)
				return port == null ? text : null;
			if (!PruneHooks(root) && port == null)
				return text;
			if (AgentHookJson.HasComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddHooksToRoot(root, number))
				return null;
			string updated = AgentHookJson.Serialize(root, text);
			return JsonNode.DeepEquals(root, ParseJson(updated)) ? updated : null;
		}
		catch (Exception error) when (AgentHookJson.IsInputError(error))
		{
			return port == null ? text : null;
		}
	}
}
