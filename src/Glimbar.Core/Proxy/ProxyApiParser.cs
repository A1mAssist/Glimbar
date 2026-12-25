using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Glimbar.Core.Proxy;

public sealed record ProxyProxies(
	ProxyMode Mode,
	string GroupName,
	string SelectedName,
	string CurrentNode,
	int? DelayMs,
	IReadOnlyList<ProxyNodeInfo> Nodes);

public static class ProxyApiParser
{
	private static readonly HashSet<string> ReservedGroups = new(StringComparer.OrdinalIgnoreCase)
	{
		"GLOBAL", "DIRECT", "REJECT", "REJECT-DROP", "PASS", "COMPATIBLE"
	};

	private static readonly string[] AdvertisementTerms =
	[
		"剩余流量", "套餐到期", "到期时间", "距离下次", "流量重置", "不显示节点", "换客户端",
		"官方网址", "备用网址", "防失联", "客服", "续费", "购买", "过期时间", "流量耗尽"
	];

	public static ProxyMode ParseModeValue(string? value) => value?.Trim().ToLowerInvariant() switch
	{
		"global" => ProxyMode.Global,
		"direct" => ProxyMode.Direct,
		_ => ProxyMode.Rule
	};

	public static string FormatModeValue(ProxyMode mode) => mode switch
	{
		ProxyMode.Global => "global",
		ProxyMode.Direct => "direct",
		_ => "rule"
	};

	public static bool TryParseMode(string json, out ProxyMode mode)
	{
		byte[]? rented = null;
		try
		{
			int count = Encoding.UTF8.GetByteCount(json);
			Span<byte> utf8 = count <= 1024 ? stackalloc byte[1024] : (rented = ArrayPool<byte>.Shared.Rent(count));
			Encoding.UTF8.GetBytes(json, utf8);
			return TryParseMode(utf8[..count], out mode);
		}
		finally
		{
			if (rented is not null)
				ArrayPool<byte>.Shared.Return(rented);
		}
	}

	public static bool TryParseMode(ReadOnlySpan<byte> utf8, out ProxyMode mode)
	{
		mode = ProxyMode.Rule;
		try
		{
			Utf8JsonReader reader = new(utf8);
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
				return false;
			bool found = false;
			ProxyMode parsed = ProxyMode.Rule;
			while (reader.Read())
			{
				if (reader.TokenType != JsonTokenType.PropertyName)
					continue;
				bool isMode = reader.ValueTextEquals("mode"u8);
				if (!reader.Read())
					return false;
				if (isMode)
				{
					if (reader.TokenType == JsonTokenType.String)
					{
						parsed = reader.ValueTextEquals("rule"u8) ? ProxyMode.Rule
							: reader.ValueTextEquals("global"u8) ? ProxyMode.Global
							: reader.ValueTextEquals("direct"u8) ? ProxyMode.Direct
							: ParseModeValue(reader.GetString());
						found = true;
					}
					else
					{
						found = false;
						if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
							reader.Skip();
					}
				}
				else if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
				{
					reader.Skip();
				}
			}
			if (reader.Read() || !found)
				return false;
			mode = parsed;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static bool TryParseTraffic(string json, out long uploadTotal, out long downloadTotal)
	{
		byte[]? rented = null;
		try
		{
			int count = Encoding.UTF8.GetByteCount(json);
			Span<byte> utf8 = count <= 1024 ? stackalloc byte[1024] : (rented = ArrayPool<byte>.Shared.Rent(count));
			Encoding.UTF8.GetBytes(json, utf8);
			return TryParseTraffic(utf8[..count], out uploadTotal, out downloadTotal);
		}
		finally
		{
			if (rented is not null)
				ArrayPool<byte>.Shared.Return(rented);
		}
	}

	public static bool TryParseTraffic(ReadOnlySpan<byte> utf8, out long uploadTotal, out long downloadTotal)
	{
		uploadTotal = 0;
		downloadTotal = 0;
		try
		{
			Utf8JsonReader reader = new(utf8);
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
				return false;
			while (reader.Read())
			{
				if (reader.TokenType != JsonTokenType.PropertyName)
					continue;
				bool isUpload = reader.ValueTextEquals("uploadTotal"u8);
				bool isDownload = reader.ValueTextEquals("downloadTotal"u8);
				if (!reader.Read())
					return false;
				if (!isUpload && !isDownload)
				{
					if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
						reader.Skip();
					continue;
				}
				long value = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long number)
					? Math.Max(0, number)
					: 0;
				if (isUpload)
					uploadTotal = value;
				else
					downloadTotal = value;
			}
			if (reader.Read())
				return false;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static bool TryParseDelay(string json, out int delayMs)
	{
		delayMs = 0;
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			if (document.RootElement.ValueKind != JsonValueKind.Object
				|| !document.RootElement.TryGetProperty("delay", out JsonElement delay)
				|| delay.ValueKind != JsonValueKind.Number
				|| !delay.TryGetInt32(out int parsed)
				|| parsed <= 0)
				return false;
			delayMs = parsed;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static bool IsConcordHello(string json)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty("hello", out JsonElement hello)
				&& hello.ValueKind == JsonValueKind.String
				&& string.Equals(hello.GetString(), "concord", StringComparison.OrdinalIgnoreCase);
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static ProxyProxies ParseProxies(string json, ProxyMode mode) => ParseProxies(Encoding.UTF8.GetBytes(json), mode);

	public static ProxyProxies ParseProxies(ReadOnlyMemory<byte> json, ProxyMode mode)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			if (document.RootElement.ValueKind != JsonValueKind.Object)
				return new(mode, "", "", "", null, Array.Empty<ProxyNodeInfo>());

			JsonElement container = document.RootElement;
			if (container.TryGetProperty("proxies", out JsonElement wrapped)
				&& wrapped.ValueKind == JsonValueKind.Object)
				container = wrapped;
			Dictionary<string, ProxyEntry> entries = new(StringComparer.Ordinal);
			List<string> order = new();
			foreach (JsonProperty property in container.EnumerateObject())
			{
				if (property.Value.ValueKind != JsonValueKind.Object)
					continue;
				string name = property.Name;
				entries[name] = ParseEntry(name, property.Value);
				order.Add(name);
			}

			ProxyEntry? group = SelectGroup(entries, order, mode);
			if (group?.All is null)
				return new(mode, "", "", "", null, Array.Empty<ProxyNodeInfo>());

			string selectedName = group.Now.Length > 0 && entries.ContainsKey(group.Now) ? group.Now : "";
			string currentNode = ResolveLeafName(group, entries);
			if (!IsUsableNodeName(currentNode))
				currentNode = "";
			int? currentDelay = currentNode.Length == 0 ? null
				: ResolveDelay(selectedName.Length > 0 ? selectedName : group.Name, entries, new HashSet<string>(StringComparer.Ordinal), 0);

			List<ProxyNodeInfo> nodes = new();
			foreach (string name in group.All)
			{
				if (!IsUsableNodeName(name) || !entries.TryGetValue(name, out ProxyEntry? node))
					continue;
				int? nodeDelay = DirectDelay(node);
				nodes.Add(new(name, nodeDelay, node.IsGroup, name == selectedName || name == currentNode));
			}
			if (nodes.Count == 0 && currentNode.Length > 0 && entries.TryGetValue(currentNode, out ProxyEntry? current))
				nodes.Add(new(current.Name, DirectDelay(current), current.IsGroup, true));

			return new(mode, group.Name, selectedName, currentNode, currentDelay, nodes);
		}
		catch (JsonException)
		{
			return new(mode, "", "", "", null, Array.Empty<ProxyNodeInfo>());
		}
	}

	public static bool IsUsableNodeName(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return false;
		string trimmed = name.Trim();
		bool hasContent = false;
		foreach (Rune rune in trimmed.EnumerateRunes())
		{
			if (Rune.IsLetterOrDigit(rune))
			{
				hasContent = true;
				break;
			}
		}
		if (!hasContent)
			return false;
		if (trimmed.Contains("http://", StringComparison.OrdinalIgnoreCase)
			|| trimmed.Contains("https://", StringComparison.OrdinalIgnoreCase)
			|| trimmed.Contains("www.", StringComparison.OrdinalIgnoreCase))
			return false;
		foreach (string term in AdvertisementTerms)
		{
			if (trimmed.Contains(term, StringComparison.OrdinalIgnoreCase))
				return false;
		}
		return true;
	}

	private static ProxyEntry ParseEntry(string name, JsonElement element)
	{
		string type = element.TryGetProperty("type", out JsonElement typeElement) && typeElement.ValueKind == JsonValueKind.String
			? typeElement.GetString() ?? ""
			: "";
		string now = element.TryGetProperty("now", out JsonElement nowElement) && nowElement.ValueKind == JsonValueKind.String
			? nowElement.GetString() ?? ""
			: "";
		List<string>? all = null;
		if (element.TryGetProperty("all", out JsonElement allElement) && allElement.ValueKind == JsonValueKind.Array)
		{
			all = new List<string>();
			foreach (JsonElement item in allElement.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } candidate)
					all.Add(candidate);
			}
		}
		int? delay = ReadLastDelay(element);
		return new(name, type, now, all, delay);
	}

	private static int? ReadLastDelay(JsonElement element)
	{
		if (!element.TryGetProperty("history", out JsonElement history) || history.ValueKind != JsonValueKind.Array)
			return null;
		int? result = null;
		foreach (JsonElement sample in history.EnumerateArray())
		{
			if (sample.ValueKind == JsonValueKind.Object
				&& sample.TryGetProperty("delay", out JsonElement delay)
				&& delay.ValueKind == JsonValueKind.Number
				&& delay.TryGetInt32(out int value)
				&& value > 0)
				result = value;
		}
		return result;
	}

	private static ProxyEntry? SelectGroup(Dictionary<string, ProxyEntry> entries, List<string> order, ProxyMode mode)
	{
		if (mode == ProxyMode.Global && entries.TryGetValue("GLOBAL", out ProxyEntry? global) && global.All is not null)
			return global;

		ProxyEntry? best = null;
		int bestLeafCount = -1;
		foreach (string name in order)
		{
			ProxyEntry entry = entries[name];
			if (entry.All is not null
				&& entry.Type.Equals("Selector", StringComparison.OrdinalIgnoreCase)
				&& !ReservedGroups.Contains(name))
			{
				int leafCount = CountSelectableLeaves(entry, entries);
				if (leafCount > bestLeafCount)
				{
					best = entry;
					bestLeafCount = leafCount;
				}
			}
		}
		if (best is not null)
			return best;
		foreach (string name in order)
		{
			ProxyEntry entry = entries[name];
			if (entry.All is not null && entry.Type.Equals("Selector", StringComparison.OrdinalIgnoreCase))
				return entry;
		}
		if (entries.TryGetValue("GLOBAL", out ProxyEntry? fallback) && fallback.All is not null)
			return fallback;
		return null;
	}

	private static int CountSelectableLeaves(ProxyEntry group, Dictionary<string, ProxyEntry> entries)
	{
		if (group.All is null)
			return 0;
		int count = 0;
		foreach (string name in group.All)
		{
			if (ReservedGroups.Contains(name) || !IsUsableNodeName(name))
				continue;
			if (entries.TryGetValue(name, out ProxyEntry? entry) && entry.All is null)
				count++;
		}
		return count;
	}

	private static string ResolveLeafName(ProxyEntry group, Dictionary<string, ProxyEntry> entries)
	{
		ProxyEntry current = group;
		HashSet<string> visited = new(StringComparer.Ordinal);
		for (int depth = 0; depth < 4; depth++)
		{
			if (!visited.Add(current.Name))
				break;
			if (current.Now.Length > 0 && entries.TryGetValue(current.Now, out ProxyEntry? next))
			{
				current = next;
				if (next.All is null)
					return next.Name;
				continue;
			}
			if (current.All is null)
				return current.Name;
			break;
		}
		return current.Name;
	}

	private static int? ResolveDelay(string name, Dictionary<string, ProxyEntry> entries, HashSet<string> visited, int depth)
	{
		if (depth >= 4 || !visited.Add(name) || !entries.TryGetValue(name, out ProxyEntry? entry))
			return null;
		int? direct = DirectDelay(entry);
		if (direct.HasValue)
			return direct;
		if (entry.Now.Length > 0)
			return ResolveDelay(entry.Now, entries, visited, depth + 1);
		return null;
	}

	private static int? DirectDelay(ProxyEntry entry) => entry.DelayMs;

	private sealed record ProxyEntry(string Name, string Type, string Now, List<string>? All, int? DelayMs)
	{
		public bool IsGroup => All is not null;
	}
}
