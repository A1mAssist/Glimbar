using System;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Notifications;

/// <summary>Maps notifications posted by desktop agent apps to the agent Glimbar also tracks itself.</summary>
public static class AgentNotificationApps
{
	public static AgentKind? Classify(string? appUserModelId, string? packageFamilyName = null, string? program = null)
	{
		string id = (appUserModelId ?? "").Trim();
		string family = (packageFamilyName ?? "").Trim();
		string executable = ExecutableName(program);
		if (Contains(id, "OpenAI.Codex") || Contains(id, "OpenAI.ChatGPT") || Contains(family, "OpenAI.Codex")
			|| executable.Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase))
			return AgentKind.Codex;
		if (Contains(id, "AnthropicClaude") || Contains(id, "Claude_") || Contains(family, "AnthropicClaude")
			|| id.Equals("Claude", StringComparison.OrdinalIgnoreCase)
			|| executable.Equals("Claude.exe", StringComparison.OrdinalIgnoreCase))
			return AgentKind.Claude;
		return null;
	}

	private static bool Contains(string value, string part) => value.Length > 0 && value.Contains(part, StringComparison.OrdinalIgnoreCase);

	private static string ExecutableName(string? program)
	{
		if (string.IsNullOrWhiteSpace(program))
			return "";
		string trimmed = program.Trim();
		int slash = trimmed.LastIndexOfAny(['\\', '/']);
		return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
	}
}
