using System;
using System.Globalization;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookCommands
{
	private const string AgentHost = "http://127.0.0.1:";

	internal static string BuildAgentUrl(int port, AgentKind agent)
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

	internal static string GetAgentKey(AgentKind agent)
	{
		return agent switch
		{
			AgentKind.Claude => "claude",
			AgentKind.Codex => "codex",
			AgentKind.Antigravity => "antigravity",
			AgentKind.OhMyPi => "omp",
			AgentKind.DeepSeekHarness => "deepseek",
			AgentKind.OpenCode => "opencode",
			AgentKind.ZCode => "zcode",
			AgentKind.Pi => "pi",
			AgentKind.Kiki => "kiki",
			AgentKind.Gemini => "gemini",
			AgentKind.Copilot => "copilot",
			AgentKind.QwenCode => "qwen",
			AgentKind.KimiCode => "kimicode",
			AgentKind.Custom => "custom",
			_ => "custom",
		};
	}

	internal static string BuildCodexCommand(int port, int maxSeconds = 2)
	{
		// Codex appends its own PowerShell exit wrapper; the trailing semicolon and exit keep an offline endpoint silent.
		return BuildLegacyCodexCommand(port, maxSeconds) + "; exit 0;";
	}

	internal static string BuildLegacyCodexCommand(int port, int maxSeconds = 2)
	{
		return $"curl.exe -s -m {maxSeconds} --data-binary \"@-\" \"{BuildAgentUrl(port, AgentKind.Codex)}\"";
	}

	internal static string BuildAntigravityCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.Antigravity) + "\"";
	}

	internal static string BuildZCodeCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.ZCode) + "\"";
	}

	internal static string BuildGeminiCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary '@-' '" + BuildAgentUrl(port, AgentKind.Gemini) + "' 2>&1 | Out-Null; exit 0";
	}

	internal static string BuildSilentAgentCommand(int port, AgentKind agent)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, agent) + "\" >nul 2>nul || exit /b 0";
	}

	internal static string BuildCmdAgentCommand(int port, AgentKind agent, string extraQuery = "")
	{
		string url = BuildAgentUrl(port, agent) + extraQuery;
		return "curl.exe -s -m 2 --data-binary @- " + url.Replace("&", "^&", StringComparison.Ordinal) + " >nul 2>nul || exit /b 0";
	}
}
