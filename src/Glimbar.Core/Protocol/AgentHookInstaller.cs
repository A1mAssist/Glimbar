using System;
using System.Collections.Generic;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

public static class AgentHookInstaller
{
	public static readonly IReadOnlyList<(string Event, string? Matcher)> ClaudeHookEvents = AgentHookStandardJson.ClaudeHookEvents;

	public static readonly IReadOnlyList<(string Event, string? Matcher)> CodexHookEvents = AgentHookStandardJson.CodexHookEvents;

	public const string AntigravityHookKey = AgentHookStandardJson.AntigravityHookKey;

	public static string BuildAgentUrl(int port, AgentKind agent) => AgentHookCommands.BuildAgentUrl(port, agent);

	// Only a candidate port. Callers must compare the entire entry with the generated template.
	internal static bool TryReadPort(string value, out int port) => AgentHookCommands.TryReadPort(value, out port);

	public static string GetAgentKey(AgentKind agent) => AgentHookCommands.GetAgentKey(agent);

	public static bool HasJsonComments(string text) => AgentHookJson.HasComments(text);

	public static string? AddClaudeHooks(string configText, int port) => AgentHookStandardJson.Edit(configText, AgentKind.Claude, port);
	public static string? AddCodexHooks(string configText, int port) => AgentHookStandardJson.Edit(configText, AgentKind.Codex, port);
	public static string? AddAntigravityHooks(string text, int port) => AgentHookStandardJson.Edit(text, AgentKind.Antigravity, port);
	public static string? AddGeminiHooks(string text, int port) => AgentHookStandardJson.Edit(text, AgentKind.Gemini, port);
	public static string? AddQwenHooks(string text, int port) => AgentHookStandardJson.Edit(text, AgentKind.QwenCode, port);
	public static string? RemoveClaudeHooks(string text) => AgentHookStandardJson.Edit(text, AgentKind.Claude, null);
	public static string? RemoveCodexHooks(string text) => AgentHookStandardJson.Edit(text, AgentKind.Codex, null);
	public static string? RemoveAntigravityBlock(string text) => AgentHookStandardJson.Edit(text, AgentKind.Antigravity, null);
	public static string? RemoveGeminiHooks(string text) => AgentHookStandardJson.Edit(text, AgentKind.Gemini, null);
	public static string? RemoveQwenHooks(string text) => AgentHookStandardJson.Edit(text, AgentKind.QwenCode, null);
	public static bool HasClaudeHooks(string text) => AgentHookStandardJson.Contains(text, AgentKind.Claude);
	public static bool HasCodexHooks(string text) => AgentHookStandardJson.Contains(text, AgentKind.Codex);
	public static bool HasAntigravityBlock(string text) => AgentHookStandardJson.Contains(text, AgentKind.Antigravity);
	public static bool HasGeminiHooks(string text) => AgentHookStandardJson.Contains(text, AgentKind.Gemini);
	public static bool HasQwenHooks(string text) => AgentHookStandardJson.Contains(text, AgentKind.QwenCode);
	public static string? AddZCodeHooks(string text, int port) => AgentHookZCodeJson.AddHooks(text, port);
	public static string? RemoveZCodeHooks(string text) => AgentHookZCodeJson.RemoveHooks(text);
	public static bool HasZCodeHooks(string text) => AgentHookZCodeJson.HasHooks(text);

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

	public static string BuildCopilotHooks(int port) => AgentHookCopilotJson.BuildHooks(port);

	public static bool HasCopilotHooks(string text) => AgentHookCopilotJson.HasHooks(text);

	public static string BuildOhMyPiBridge(int port) => AgentHookBridges.BuildOhMyPiBridge(port);

	public static string BuildPiBridge(int port) => AgentHookBridges.BuildPiBridge(port);

	public static string BuildDeepSeekBridge(int port) => AgentHookBridges.BuildDeepSeekBridge(port);

	public static string BuildOpenCodeBridge(int port) => AgentHookBridges.BuildOpenCodeBridge(port);

	public static bool IsManagedBridge(string text, AgentKind agent) => AgentHookBridges.IsManagedBridge(text, agent);

	public static string? AddDeepSeekPlugin(string text, string pluginUrl, int port) => AgentHookDeepSeek.AddPlugin(text, pluginUrl, port);

	public static string? RemoveDeepSeekPlugin(string text) => AgentHookDeepSeek.RemovePlugin(text);

	public static bool HasDeepSeekPlugin(string text) => AgentHookDeepSeek.HasPlugin(text);
}
