using System;
using System.Collections.Generic;
using System.Text;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookToml
{
	private const string KikiBeginMarker = "# glimbar:kiki:begin";
	private const string KikiEndMarker = "# glimbar:kiki:end";
	private const string KimiCodeBeginMarker = "# glimbar:kimicode:begin";
	private const string KimiCodeEndMarker = "# glimbar:kimicode:end";

	private static readonly string[] KikiHookEvents =
	[
		"SessionStart",
		"SessionEnd",
		"TurnStarted",
		"PreToolUse",
		"PostToolUse",
		"PostToolUseFailure",
		"PermissionRequest",
		"PermissionResult",
		"Stop",
		"StopFailure",
		"Interrupt"
	];

	private enum KikiHookShape
	{
		None,
		Legacy,
		V2,
		Unsupported
	}

	internal static string? AddKikiHooks(string text, int port)
	{
		return AddTomlHooks(text, port, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true);
	}

	internal static string? RemoveKikiHooks(string text) => RemoveTomlHooks(text, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true);

	internal static bool HasKikiHooks(string text) => TryLocateTomlHooksBlock(text, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true, out _, out _, out _);

	internal static string? AddKimiCodeHooks(string text, int port)
	{
		return AddTomlHooks(text, port, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false);
	}

	internal static string? RemoveKimiCodeHooks(string text) => RemoveTomlHooks(text, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false);

	internal static bool HasKimiCodeHooks(string text) => TryLocateTomlHooksBlock(text, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false, out _, out _, out _);

	private static string? AddTomlHooks(string text, int port, AgentKind agent, string beginMarker, string endMarker, bool allowV2)
	{
		if (port is <= 0 or > 65535)
			return null;
		string? existing = RemoveTomlHooks(text, agent, beginMarker, endMarker, allowV2);
		if (existing == null)
			return null;
		KikiHookShape shape = DetectKikiHookShape(existing);
		if (shape == KikiHookShape.Unsupported || (!allowV2 && shape == KikiHookShape.V2))
			return null;
		string newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		string block = BuildTomlHooksBlock(agent, port, allowV2 && shape == KikiHookShape.V2, newline, beginMarker, endMarker);
		if (existing.Length == 0)
			return block;
		return existing.EndsWith('\n') ? existing + block : existing + newline + block;
	}

	private static string? RemoveTomlHooks(string text, AgentKind agent, string beginMarker, string endMarker, bool allowV2)
	{
		List<(int Start, int EndExclusive)>? begins = AgentHookText.FindMarkerLines(text, beginMarker);
		List<(int Start, int EndExclusive)>? ends = AgentHookText.FindMarkerLines(text, endMarker);
		if (begins == null || ends == null)
			return null;
		if (begins.Count == 0 && ends.Count == 0)
			return text;
		if (!TryLocateTomlHooksBlock(text, agent, beginMarker, endMarker, allowV2, out int begin, out int end, out _))
			return null;
		return text.Remove(begin, end - begin);
	}

	private static string BuildTomlHooksBlock(AgentKind agent, int port, bool v2Legacy, string newline, string beginMarker, string endMarker)
	{
		string header = v2Legacy ? "[[hooks.legacy]]" : "[[hooks]]";
		string command = EscapeTomlBasicString(AgentHookCommands.BuildSilentAgentCommand(port, agent));
		var builder = new StringBuilder();
		builder.Append(beginMarker).Append(newline);
		for (int index = 0; index < KikiHookEvents.Length; index++)
		{
			builder.Append(header).Append(newline);
			builder.Append("event = \"").Append(KikiHookEvents[index]).Append("\"").Append(newline);
			builder.Append("command = \"").Append(command).Append("\"").Append(newline);
			builder.Append("timeout = 3").Append(newline);
			if (index + 1 < KikiHookEvents.Length)
				builder.Append(newline);
		}
		builder.Append(endMarker).Append(newline);
		return builder.ToString();
	}

	private static bool TryLocateTomlHooksBlock(string text, AgentKind agent, string beginMarker, string endMarker, bool allowV2, out int begin, out int end, out string block)
	{
		begin = 0;
		end = 0;
		block = "";
		List<(int Start, int EndExclusive)>? begins = AgentHookText.FindMarkerLines(text, beginMarker);
		List<(int Start, int EndExclusive)>? ends = AgentHookText.FindMarkerLines(text, endMarker);
		if (begins == null || ends == null || begins.Count != 1 || ends.Count != 1 || begins[0].Start >= ends[0].Start)
			return false;
		begin = begins[0].Start;
		end = ends[0].EndExclusive;
		block = text[begin..end];
		string normalized = block.Replace("\r\n", "\n", StringComparison.Ordinal);
		string[] lines = normalized.TrimEnd('\n').Split('\n');
		if (lines.Length < 3 || lines[0].Trim() != beginMarker || lines[^1].Trim() != endMarker)
			return false;
		if (!AgentHookCommands.TryReadPort(normalized, out int port))
			return false;
		string commandLine = "command = \"" + EscapeTomlBasicString(AgentHookCommands.BuildSilentAgentCommand(port, agent)) + "\"";
		const string eventPrefix = "event = \"";
		string? header = null;
		int state = 0;
		bool sawHook = false;
		var seenEvents = new List<string>(KikiHookEvents.Length);
		for (int index = 1; index < lines.Length - 1; index++)
		{
			string line = lines[index].Trim();
			if (line.Length == 0)
				continue;
			if (line is "[[hooks]]" or "[[hooks.legacy]]")
			{
				if (!allowV2 && line == "[[hooks.legacy]]")
					return false;
				if (state is not (0 or 4))
					return false;
				if (header != null && header != line)
					return false;
				header = line;
				state = 1;
				sawHook = true;
				continue;
			}
			if (state == 1 && line.StartsWith(eventPrefix, StringComparison.Ordinal) && line.EndsWith('"'))
			{
				if (line.Length <= eventPrefix.Length + 1)
					return false;
				string eventName = line[eventPrefix.Length..^1];
				if (Array.IndexOf(KikiHookEvents, eventName) < 0 || seenEvents.Contains(eventName))
					return false;
				seenEvents.Add(eventName);
				state = 2;
				continue;
			}
			if (state == 2 && line == commandLine)
			{
				state = 3;
				continue;
			}
			if (state == 3 && line == "timeout = 3")
			{
				state = 4;
				continue;
			}
			return false;
		}
		return sawHook && state == 4 && seenEvents.Count == KikiHookEvents.Length;
	}

	private static KikiHookShape DetectKikiHookShape(string text)
	{
		KikiHookShape shape = KikiHookShape.None;
		bool inRoot = true;
		string? multiline = null;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r').TrimStart('\uFEFF');
			string visible = StripTomlStructure(line, ref multiline).Trim();
			if (visible.Length == 0)
				continue;
			if (visible.StartsWith("[", StringComparison.Ordinal))
			{
				bool isArray = visible.StartsWith("[[", StringComparison.Ordinal) && visible.EndsWith("]]", StringComparison.Ordinal);
				bool isTable = !isArray && visible.EndsWith("]", StringComparison.Ordinal);
				if (!isArray && !isTable)
					continue;
				string name = isArray ? visible[2..^2].Trim() : visible[1..^1].Trim();
				inRoot = false;
				if (name == "hooks")
				{
					KikiHookShape next = isArray ? KikiHookShape.Legacy : KikiHookShape.V2;
					if (!TryMergeKikiHookShape(ref shape, next))
						return KikiHookShape.Unsupported;
				}
				else if (name.StartsWith("hooks.", StringComparison.Ordinal))
				{
					if (shape == KikiHookShape.Legacy && !isArray)
						continue;
					if (!TryMergeKikiHookShape(ref shape, KikiHookShape.V2))
						return KikiHookShape.Unsupported;
				}
				continue;
			}
			if (inRoot && IsRootHooksAssignment(visible))
				return KikiHookShape.Unsupported;
		}
		return shape;
	}

	private static bool TryMergeKikiHookShape(ref KikiHookShape shape, KikiHookShape next)
	{
		if (shape == KikiHookShape.None)
		{
			shape = next;
			return true;
		}
		return shape == next;
	}

	private static bool IsRootHooksAssignment(string visible)
	{
		string trimmed = visible.Trim();
		int equals = trimmed.IndexOf('=');
		if (equals <= 0)
			return false;
		string key = trimmed[..equals].Trim();
		return key == "hooks" || key.StartsWith("hooks.", StringComparison.Ordinal);
	}

	private static string StripTomlStructure(string line, ref string? multiline)
	{
		var visible = new StringBuilder(line.Length);
		int index = 0;
		while (index < line.Length)
		{
			if (multiline != null)
			{
				int close = FindTomlTripleClose(line, multiline, index);
				if (close < 0)
					break;
				index = close + 3;
				multiline = null;
				continue;
			}
			char current = line[index];
			if (current == '#')
				break;
			if (current is '"' or '\'')
			{
				if (index + 2 < line.Length && line[index + 1] == current && line[index + 2] == current)
				{
					string delimiter = current == '"' ? "\"\"\"" : "'''";
					int close = FindTomlTripleClose(line, delimiter, index + 3);
					if (close < 0)
					{
						multiline = delimiter;
						break;
					}
					index = close + 3;
					continue;
				}
				char quote = current;
				index++;
				while (index < line.Length)
				{
					char next = line[index++];
					if (quote == '"' && next == '\\' && index < line.Length)
					{
						index++;
						continue;
					}
					if (next == quote)
						break;
				}
				continue;
			}
			visible.Append(current);
			index++;
		}
		return visible.ToString();
	}

	private static int FindTomlTripleClose(string line, string delimiter, int start)
	{
		int index = line.IndexOf(delimiter, start, StringComparison.Ordinal);
		while (index >= 0)
		{
			if (delimiter[0] == '"')
			{
				int slashes = 0;
				for (int before = index - 1; before >= 0 && line[before] == '\\'; before--)
					slashes++;
				if ((slashes & 1) == 1)
				{
					index = line.IndexOf(delimiter, index + 1, StringComparison.Ordinal);
					continue;
				}
			}
			return index;
		}
		return -1;
	}

	private static string EscapeTomlBasicString(string value)
	{
		return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
	}
}
