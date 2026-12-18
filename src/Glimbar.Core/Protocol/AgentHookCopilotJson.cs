using System;
using System.Text.Json.Nodes;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookCopilotJson
{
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

	private static JsonObject CreateHook(int port, string eventName)
	{
		return new JsonObject
		{
			["type"] = "command",
			["exec"] = "cmd.exe",
			["args"] = new JsonArray("/d", "/s", "/c", AgentHookCommands.BuildCmdAgentCommand(port, AgentKind.Copilot, "&event=" + eventName)),
			["timeoutSec"] = 5
		};
	}

	private static bool IsGeneratedHook(JsonNode? node, string eventName, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["args"] is JsonArray { Count: 4 } args
			&& args[3] is JsonValue commandNode && commandNode.TryGetValue<string>(out string? command)
			&& AgentHookCommands.TryReadPort(command, out port)
			&& hook["timeoutSec"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateHook(port, eventName));
	}

	internal static string BuildHooks(int port)
	{
		var root = new JsonObject { ["version"] = 1 };
		var hooks = new JsonObject();
		root.Add("hooks", hooks);
		foreach (string eventName in CopilotHookEvents)
		{
			hooks.Add(eventName, new JsonArray(CreateHook(port, eventName)));
		}
		return AgentHookJson.Serialize(root, "\n");
	}

	internal static bool HasHooks(string text)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(text))
				return false;
			var root = JsonNode.Parse(text, documentOptions: AgentHookJson.Options) as JsonObject;
			if (root == null
				|| root["version"] is not JsonValue versionNode || !versionNode.TryGetValue<int>(out int version) || version != 1
				|| root["hooks"] is not JsonObject hooks || hooks.Count != CopilotHookEvents.Length)
				return false;
			int? port = null;
			foreach (string eventName in CopilotHookEvents)
			{
				if (hooks[eventName] is not JsonArray { Count: 1 } entries
					|| !IsGeneratedHook(entries[0], eventName, out int eventPort)
					|| (port.HasValue && port.Value != eventPort))
					return false;
				port = eventPort;
			}
			return port.HasValue
				&& JsonNode.DeepEquals(root, JsonNode.Parse(BuildHooks(port.Value), documentOptions: AgentHookJson.Options));
		}
		catch (Exception error) when (AgentHookJson.IsInputError(error))
		{
			return false;
		}
	}
}
