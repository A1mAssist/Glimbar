using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Glimbar.Core.Clipboard;

public static class ExtensionManifestReader
{
	private static readonly string[] Actions = ["action", "browser_action", "page_action"];
	private static readonly JsonDocumentOptions Options = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	private static string? ReadObject(string json, Func<JsonElement, string?> select)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(json, Options);
			return document.RootElement.ValueKind == JsonValueKind.Object ? select(document.RootElement) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string? ReadString(JsonElement element, string key) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out JsonElement value) &&
		value.ValueKind == JsonValueKind.String ? value.GetString() : null;

	public static string? ReadExtensionName(string manifestJson, Func<string, string?> message) => ReadObject(manifestJson, manifest =>
	{
		if (!manifest.TryGetProperty("manifest_version", out _) || ReadString(manifest, "name") is not { Length: > 0 } name)
			return null;
		if (name.Length < 8 || !name.StartsWith("__MSG_", StringComparison.Ordinal) || !name.EndsWith("__", StringComparison.Ordinal))
			return name;
		string key = name[6..^2];
		return message(key) ?? key;
	});

	public static string? ReadPopupPath(string manifestJson) => ReadObject(manifestJson, manifest =>
	{
		foreach (string key in Actions)
		{
			if (manifest.TryGetProperty(key, out JsonElement action) && ReadString(action, "default_popup") is { Length: > 0 } popup)
				return popup.TrimStart('/');
		}
		return null;
	});

	public static string? ReadOptionsPagePath(string manifestJson) => ReadObject(manifestJson, manifest =>
	{
		if (manifest.TryGetProperty("options_ui", out JsonElement options) && ReadString(options, "page") is { Length: > 0 } page)
			return page.TrimStart('/');
		return ReadString(manifest, "options_page") is { Length: > 0 } legacy ? legacy.TrimStart('/') : null;
	});

	public static string? ReadIconPath(string manifestJson, int requestedSize = 32) =>
		ReadObject(manifestJson, manifest => SelectIcon(manifest, requestedSize));

	private static string? SelectIcon(JsonElement manifest, int requestedSize)
	{
		var icons = new List<(int Size, string File)>();
		void AddIcons(JsonElement source)
		{
			if (source.ValueKind == JsonValueKind.String && source.GetString() is { Length: > 0 } path)
				icons.Add((requestedSize, path));
			if (source.ValueKind != JsonValueKind.Object)
				return;
			foreach (JsonProperty entry in source.EnumerateObject())
			{
				if (int.TryParse(entry.Name, out int size) && entry.Value.ValueKind == JsonValueKind.String &&
					entry.Value.GetString() is { Length: > 0 } file)
					icons.Add((size, file));
			}
		}

		if (manifest.TryGetProperty("icons", out JsonElement primary))
			AddIcons(primary);
		if (icons.Count == 0)
		{
			foreach (string key in Actions)
			{
				if (manifest.TryGetProperty(key, out JsonElement action) && action.ValueKind == JsonValueKind.Object &&
					action.TryGetProperty("default_icon", out JsonElement fallback))
					AddIcons(fallback);
			}
		}

		// Prefer the smallest size that does not require upscaling, otherwise the largest available.
		(int Size, string File)? best = null;
		foreach (var icon in icons)
		{
			if (best is not { } current || (current.Size < requestedSize
				? icon.Size > current.Size : icon.Size >= requestedSize && icon.Size < current.Size))
				best = icon;
		}
		return best?.File.TrimStart('/');
	}

	public static string ReadDefaultLocale(string manifestJson) =>
		ReadObject(manifestJson, manifest => ReadString(manifest, "default_locale")) is { Length: > 0 } locale ? locale : "en";

	public static string? ReadLocalizedMessage(string messagesJson, string messageKey) => ReadObject(messagesJson, messages =>
	{
		foreach (JsonProperty entry in messages.EnumerateObject())
		{
			if (string.Equals(entry.Name, messageKey, StringComparison.OrdinalIgnoreCase) && entry.Value.ValueKind == JsonValueKind.Object &&
				entry.Value.TryGetProperty("message", out JsonElement message))
				return message.ValueKind == JsonValueKind.String ? message.GetString() : null;
		}
		return null;
	});
}
