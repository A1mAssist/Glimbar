using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

// Edit only the block-style hooks.outbound list. Keep user lines verbatim and decline
// constructs whose extent or meaning cannot be established from a single document.
internal static class HermesConfigEditor
{
	private const string Begin = "# Glimbar: begin (AI agents on the island; Disconnect in Glimbar removes this)";
	private const string End = "# Glimbar: end";
	private const int EntryLines = 4;

	private static string[] Entry(int port, string indent) =>
	[
		indent + "- name: glimbar",
		indent + "  url: " + AgentHookInstaller.BuildAgentUrl(port, AgentKind.Hermes),
		indent + "  events: [" + string.Join(", ", AgentHookInstaller.AntigravityEventNames) + "]",
		indent + "  timeout: 2"
	];

	private sealed record Section(Node? Hooks, Node? Outbound, int BeginLine, int EndLine, int? Port)
	{
		public int FieldIndent => Hooks?.Children.FirstOrDefault()?.Indent ?? 2;
		public int ItemIndent => Outbound?.Children.FirstOrDefault()?.Indent ?? FieldIndent + 2;

		public int RemoveEntry(List<string> lines)
		{
			// Old markers may also enclose hooks: and/or outbound:. Both are shared.
			int first = EndLine - EntryLines;
			lines.RemoveRange(first, EntryLines + 1);
			lines.RemoveAt(BeginLine);
			return first - 1;
		}
	}

	public static bool Contains(string text) => Read(text, out _, out _)?.Port != null;

	public static string? Edit(string text, int? port)
	{
		var section = Read(text, out var lines, out var newline);
		if (section == null || port is <= 0 or > 65535)
			return null;
		if (section.Port == null && port == null)
			return text;

		int insert;
		if (section.Port != null)
			insert = section.RemoveEntry(lines);
		else if (section.Outbound != null)
			insert = section.Outbound.Line + 1;
		else
		{
			if (section.Hooks == null)
				lines.Add("hooks:");
			insert = section.Hooks == null ? lines.Count : section.Hooks.Line + 1;
			lines.Insert(insert++, new string(' ', section.FieldIndent) + "outbound:");
		}

		var output = new List<string>(lines);
		if (port is int number)
		{
			string indent = new(' ', section.ItemIndent);
			output.InsertRange(insert, [indent + Begin, .. Entry(number, indent), indent + End]);
		}
		bool finalNewline = text.EndsWith('\n') || (port != null && insert == lines.Count);
		string updated = string.Join(newline, output) + (finalNewline ? newline : "");
		var verified = Read(updated, out var remaining, out _);
		if (verified?.Outbound == null || verified.Port != port)
			return null;
		if (verified.Port != null)
			verified.RemoveEntry(remaining);
		return lines.SequenceEqual(remaining) ? updated : null;
	}

	private static Section? Read(string text, out List<string> lines, out string newline)
	{
		newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		lines = text.Split(newline).ToList();
		if (lines[^1].Length == 0)
			lines.RemoveAt(lines.Count - 1);

		int begin = -1, end = -1;
		var tokens = new List<Node>();
		for (int i = 0; i < lines.Count; i++)
		{
			string line = lines[i];
			if (line.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or '\uFEFF'))
				return null;
			string content = line.TrimStart(' ');
			if (content.StartsWith("# Glimbar:", StringComparison.Ordinal))
			{
				if (content == Begin && begin < 0)
					begin = i;
				else if (content == End && begin >= 0 && end < 0)
					end = i;
				else
					return null;
			}
			if (content.Length > 0 && !content.StartsWith('#') && !Tokenize(tokens, i, line.Length - content.Length, content))
				return null;
		}

		var root = new List<Node>();
		int cursor = 0;
		if (tokens.Count > 0 && (tokens[0].Indent != 0 || tokens[0].IsItem
			|| !ReadBlock(tokens, ref cursor, root, 0) || cursor != tokens.Count))
			return null;
		var hooks = root.Find(node => node.Key == "hooks");
		var outbound = hooks?.Children.Find(node => node.Key == "outbound");
		if (hooks != null && (hooks.HasValue || hooks.Children.Exists(node => node.IsItem)))
			return null;
		if (outbound != null && (outbound.HasValue || outbound.Children.Exists(node => !node.IsMappingItem)))
			return null;
		if (begin < 0)
			return new Section(hooks, outbound, -1, -1, null);
		int first = end - EntryLines;
		if (hooks == null || outbound == null || first <= begin)
			return null;

		var item = outbound.Children.Find(node => node.Line == first);
		if (item == null || item.Children.Count != EntryLines || !AgentHookInstaller.TryReadPort(lines[first + 1], out int port))
			return null;
		int indent = lines[begin].Length - Begin.Length;
		bool knownPlacement = (first - begin) switch
		{
			1 => indent == item.Indent || indent == outbound.Indent,
			2 => indent == outbound.Indent && begin + 1 == outbound.Line,
			3 => indent == 0 && begin + 1 == hooks.Line && begin + 2 == outbound.Line,
			_ => false
		};
		if (!knownPlacement || lines[end].Length - End.Length != indent
			|| !lines.GetRange(first, EntryLines).SequenceEqual(Entry(port, new string(' ', item.Indent))))
			return null;
		return new Section(hooks, outbound, begin, end, port);
	}

	// A dash and its first inline mapping key are separate nodes. This also lets us
	// spot fields appended to the managed item after its closing comment.
	private sealed class Node(int line, int indent, string? key, bool hasValue)
	{
		public int Line { get; } = line;
		public int Indent { get; } = indent;
		public string? Key { get; } = key;
		public bool IsItem => Key == null;
		public bool IsMappingItem => IsItem && Children is [{ IsItem: false }, ..];
		public bool HasValue { get; } = hasValue;
		public List<Node> Children { get; } = [];
	}

	private static bool ReadBlock(List<Node> tokens, ref int cursor, List<Node> nodes, int depth)
	{
		if (depth > 64)
			return false;
		var first = tokens[cursor];
		var keys = new HashSet<string>(StringComparer.Ordinal);
		while (cursor < tokens.Count && tokens[cursor].Indent == first.Indent && tokens[cursor].IsItem == first.IsItem)
		{
			var node = tokens[cursor++];
			if (node.Key != null && !keys.Add(node.Key))
				return false;
			nodes.Add(node);
			if (cursor == tokens.Count)
				break;
			var next = tokens[cursor];
			// A mapping value can be a sequence with its dash at the key's indent.
			if (next.Indent > node.Indent || (next.Indent == node.Indent && !node.IsItem && next.IsItem))
			{
				if (node.HasValue || !ReadBlock(tokens, ref cursor, node.Children, depth + 1))
					return false;
			}
		}
		return true;
	}

	private static bool Tokenize(List<Node> tokens, int line, int indent, string content)
	{
		int comment = content.IndexOf(" #", StringComparison.Ordinal);
		content = (comment < 0 ? content : content[..comment]).TrimEnd(' ');
		if (content == "-" || content.StartsWith("- ", StringComparison.Ordinal))
		{
			string rest = content[1..].TrimStart(' ');
			bool mapping = IsMapping(rest);
			tokens.Add(new Node(line, indent, null, rest.Length > 0 && !mapping));
			if (!mapping)
				return rest.Length == 0 || IsScalar(rest);
			indent += content.Length - rest.Length;
			content = rest;
		}
		if (!IsMapping(content))
			return false;
		int colon = content.IndexOf(':');
		string key = content[..colon];
		if (key.Length == 0 || !key.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.'))
			return false;
		string value = content[(colon + 1)..].TrimStart(' ');
		tokens.Add(new Node(line, indent, key, value.Length > 0));
		if (value.StartsWith('[') && value.EndsWith(']'))
		{
			string list = value[1..^1].Trim(' ');
			return list.Length == 0 || list.Split(',').All(part => IsScalar(part.Trim(' ')));
		}
		return value.Length == 0 || value == "{}" || IsScalar(value);
	}

	private static bool IsMapping(string value) => value.Contains(": ", StringComparison.Ordinal) || value.EndsWith(':');

	private static bool IsScalar(string value)
	{
		if (value.Length == 0)
			return false;
		if (value[0] is '\'' or '"')
			return value.Length >= 2 && value[^1] == value[0] && !value[1..^1].Contains(value[0])
				&& (value[0] != '"' || !value.Contains('\\'));
		return !",!&*|>%@`#?:".Contains(value[0]) && value != "-" && !value.StartsWith("- ", StringComparison.Ordinal)
			&& !IsMapping(value) && value.IndexOfAny(['[', ']', '{', '}']) < 0;
	}
}
