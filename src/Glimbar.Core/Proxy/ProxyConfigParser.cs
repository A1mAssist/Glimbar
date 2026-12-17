using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Glimbar.Core.Proxy;

public readonly record struct ProxyHttpConfig(string Address, string Secret);

public readonly record struct NyanpasuConfig(string Address, string Secret);

public static class ProxyConfigParser
{
	public static bool ParseVergeControllerEnabled(string yaml)
	{
		return ParseScalars(yaml).TryGetValue("enable_external_controller", out string? value)
			&& value.Equals("true", StringComparison.OrdinalIgnoreCase);
	}

	public static ProxyHttpConfig ParseClashController(string yaml)
	{
		Dictionary<string, string> values = ParseScalars(yaml);
		values.TryGetValue("external-controller", out string? address);
		values.TryGetValue("secret", out string? secret);
		return new(TrimOrEmpty(address), TrimOrEmpty(secret));
	}

	public static NyanpasuConfig ParseNyanpasuConfig(string yaml)
	{
		Dictionary<string, string> values = ParseScalars(yaml);
		string host = values.TryGetValue("external_controller.host", out string? configuredHost)
			? configuredHost.Trim()
			: "127.0.0.1";
		if (host.Length == 0)
			host = "127.0.0.1";

		string? portText = null;
		if (values.TryGetValue("external_controller.port.start_port", out string? startPort))
			portText = startPort;
		else if (values.TryGetValue("external_controller.port", out string? directPort))
			portText = directPort;

		int port = int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort)
			&& parsedPort is > 0 and <= 65535 ? parsedPort : 17650;
		values.TryGetValue("overrides.secret", out string? secret);
		string address = host.Contains(':') && !host.StartsWith('[') ? $"[{host}]:{port}" : $"{host}:{port}";
		return new(NormalizeControllerAddress(address) ?? "", TrimOrEmpty(secret));
	}

	public static ProxyHttpConfig ParseFlClashPreferences(string json)
	{
		try
		{
			using JsonDocument outer = JsonDocument.Parse(json);
			if (!outer.RootElement.TryGetProperty("flutter.config", out JsonElement configElement))
				return default;

			using JsonDocument? innerFromString = configElement.ValueKind == JsonValueKind.String
				? JsonDocument.Parse(configElement.GetString() ?? "")
				: null;
			JsonElement config = innerFromString?.RootElement ?? configElement;
			if (config.ValueKind != JsonValueKind.Object
				|| !config.TryGetProperty("patchClashConfig", out JsonElement patch)
				|| patch.ValueKind != JsonValueKind.Object)
				return default;

			string address = patch.TryGetProperty("external-controller", out JsonElement controller)
				&& controller.ValueKind == JsonValueKind.String
				? controller.GetString()?.Trim() ?? ""
				: "";
			string secret = patch.TryGetProperty("secret", out JsonElement secretElement)
				&& secretElement.ValueKind == JsonValueKind.String
				? secretElement.GetString()?.Trim() ?? ""
				: "";
			return new(address.Length == 0 ? "" : NormalizeControllerAddress(address) ?? "", secret);
		}
		catch (JsonException)
		{
			return default;
		}
	}

	public static string? NormalizeControllerAddress(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return null;
		string text = value.Trim();
		if (!text.Contains("://", StringComparison.Ordinal))
			text = "http://" + text;
		if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)
			|| uri.Scheme is not ("http" or "https")
			|| string.IsNullOrEmpty(uri.Host)
			|| uri.UserInfo.Length > 0)
			return null;

		string host = uri.Host;
		if (host is "0.0.0.0" or "::" or "[::]")
			host = "127.0.0.1";
		try
		{
			UriBuilder normalized = new(uri)
			{
				Host = host,
				Path = "",
				Query = "",
				Fragment = ""
			};
			return normalized.Uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
		}
		catch (UriFormatException)
		{
			return null;
		}
	}

	private static string TrimOrEmpty(string? value) => value?.Trim() ?? "";

	// The client configs only need scalar lookup. List syntax and anchors are intentionally ignored.
	private static Dictionary<string, string> ParseScalars(string yaml)
	{
		Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
		if (string.IsNullOrEmpty(yaml))
			return values;

		string normalized = yaml.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
		List<(int Indent, string Key)> sections = new();
		foreach (string rawLine in normalized.Split('\n'))
		{
			if (string.IsNullOrWhiteSpace(rawLine))
				continue;
			int indent = 0;
			while (indent < rawLine.Length && rawLine[indent] == ' ')
				indent++;
			string content = rawLine[indent..].TrimEnd();
			if (content.Length == 0 || content[0] == '#' || content.StartsWith("---", StringComparison.Ordinal)
				|| content.StartsWith("...", StringComparison.Ordinal) || content[0] == '-')
				continue;

			int colon = FindColon(content);
			if (colon <= 0)
				continue;
			string key = Unquote(content[..colon].Trim());
			if (key.Length == 0)
				continue;
			string value = StripComment(content[(colon + 1)..]).Trim();

			while (sections.Count > 0 && indent <= sections[^1].Indent)
				sections.RemoveAt(sections.Count - 1);
			string path = sections.Count == 0 ? key : sections[^1].Key + "." + key;
			if (value.Length == 0)
			{
				sections.Add((indent, path));
				continue;
			}

			string scalar = Unquote(value);
			values[path] = scalar is "null" or "~" ? "" : scalar;
		}
		return values;
	}

	private static int FindColon(string text)
	{
		char quote = '\0';
		for (int index = 0; index < text.Length; index++)
		{
			char character = text[index];
			if (quote != '\0')
			{
				if (character == quote && (quote == '\'' || index == 0 || text[index - 1] != '\\'))
					quote = '\0';
				continue;
			}
			if (character is '\'' or '"')
			{
				quote = character;
				continue;
			}
			if (character == ':')
				return index;
			if (character == '#')
				return -1;
		}
		return -1;
	}

	private static string StripComment(string text)
	{
		char quote = '\0';
		for (int index = 0; index < text.Length; index++)
		{
			char character = text[index];
			if (quote != '\0')
			{
				if (character == quote && (quote == '\'' || index == 0 || text[index - 1] != '\\'))
					quote = '\0';
				continue;
			}
			if (character is '\'' or '"')
				quote = character;
			else if (character == '#' && (index == 0 || char.IsWhiteSpace(text[index - 1])))
				return text[..index];
		}
		return text;
	}

	private static string Unquote(string text)
	{
		if (text.Length < 2)
			return text;
		if (text[0] == '\'' && text[^1] == '\'')
			return text[1..^1].Replace("''", "'");
		if (text[0] != '"' || text[^1] != '"')
			return text;
		string inner = text[1..^1];
		return inner.Replace("\\\"", "\"", StringComparison.Ordinal)
			.Replace("\\\\", "\\", StringComparison.Ordinal)
			.Replace("\\n", "\n", StringComparison.Ordinal)
			.Replace("\\t", "\t", StringComparison.Ordinal);
	}
}
