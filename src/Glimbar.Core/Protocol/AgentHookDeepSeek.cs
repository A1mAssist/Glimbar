using System;
using System.Collections.Generic;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookDeepSeek
{
	private const string DeepSeekBeginMarker = "# glimbar:deepseek:begin";
	private const string DeepSeekEndMarker = "# glimbar:deepseek:end";

	internal static string? AddPlugin(string text, string pluginUrl, int port)
	{
		if (string.IsNullOrWhiteSpace(pluginUrl) || pluginUrl.IndexOfAny(['\r', '\n', '\0']) >= 0 || port is <= 0 or > 65535)
			return null;
		string? existing = RemoveBlock(text);
		if (existing == null)
			return null;
		string newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		string block = BuildBlock(pluginUrl, port, newline);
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

	internal static string? RemovePlugin(string text) => RemoveBlock(text);

	internal static bool HasPlugin(string text) => TryLocateBlock(text, out _, out _, out _);

	private static string BuildBlock(string pluginUrl, int port, string newline)
	{
		string quotedPath = "'" + pluginUrl.Replace("'", "''", StringComparison.Ordinal) + "'";
		string quotedUrl = "'" + AgentHookCommands.BuildAgentUrl(port, AgentKind.DeepSeekHarness).Replace("'", "''", StringComparison.Ordinal) + "'";
		return DeepSeekBeginMarker + newline
			+ "- insert:" + newline
			+ "    - id: glimbar-agent" + newline
			+ "      name: " + quotedPath + newline
			+ "      config:" + newline
			+ "        url: " + quotedUrl + newline
			+ DeepSeekEndMarker + newline;
	}

	private static string? RemoveBlock(string text)
	{
		List<(int Start, int EndExclusive)>? begins = AgentHookText.FindMarkerLines(text, DeepSeekBeginMarker);
		List<(int Start, int EndExclusive)>? ends = AgentHookText.FindMarkerLines(text, DeepSeekEndMarker);
		if (begins == null || ends == null)
			return null;
		if (begins.Count == 0 && ends.Count == 0)
			return text;
		if (!TryLocateBlock(text, out int begin, out int end, out _))
			return null;
		return text.Remove(begin, end - begin);
	}

	private static bool TryLocateBlock(string text, out int begin, out int end, out string block)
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
