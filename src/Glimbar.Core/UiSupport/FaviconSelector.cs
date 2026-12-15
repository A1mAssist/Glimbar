using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.UiSupport;

public static class FaviconSelector
{
	public sealed record IconCandidate(Uri Url, int Size, int Score);

	private const int DefaultTouchIconSize = 180;

	public static IReadOnlyList<IconCandidate> SelectFromHtml(string html, Uri baseUri)
	{
		var icons = new List<IconCandidate>();
		foreach (var link in ReadLinks(html))
		{
			string href = WebUtility.HtmlDecode(link.GetValueOrDefault("href", "").Trim());
			if (ResolveHttpUri(baseUri, href) is not Uri url || IsUnsupportedIcon(url, link.GetValueOrDefault("type", "")))
				continue;

			int size = ParseMaxSize(link.GetValueOrDefault("sizes", ""));
			var relations = link.GetValueOrDefault("rel", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (relations.Any(rel => rel.StartsWith("apple-touch-icon", StringComparison.OrdinalIgnoreCase)))
			{
				if (size == 0) size = DefaultTouchIconSize;
				icons.Add(new(url, size, 2000 + size));
			}
			else if (relations.Contains("icon", StringComparer.OrdinalIgnoreCase))
			{
				icons.Add(new(url, size, 1000 + (size > 0 ? size : 16)));
			}
		}
		return icons.OrderByDescending(icon => icon.Score).ToList().AsReadOnly();
	}

	public static Uri? FindManifestUri(string html, Uri baseUri)
	{
		foreach (var link in ReadLinks(html))
		{
			if (!link.GetValueOrDefault("rel", "").Split(' ').Contains("manifest", StringComparer.OrdinalIgnoreCase))
				continue;
			string href = WebUtility.HtmlDecode(link.GetValueOrDefault("href", "").Trim());
			if (ResolveHttpUri(baseUri, href) is Uri url) return url;
		}
		return null;
	}

	public static IReadOnlyList<IconCandidate> SelectFromManifest(string manifestJson, Uri baseUri)
	{
		try
		{
			using var document = JsonDocument.Parse(manifestJson);
			if (document.RootElement.ValueKind != JsonValueKind.Object ||
				!document.RootElement.TryGetProperty("icons", out var entries) || entries.ValueKind != JsonValueKind.Array)
				return [];

			var icons = new List<IconCandidate>();
			foreach (var entry in entries.EnumerateArray())
			{
				if (entry.ValueKind != JsonValueKind.Object ||
					ResolveHttpUri(baseUri, GetStringProperty(entry, "src")) is not Uri url ||
					IsUnsupportedIcon(url, GetStringProperty(entry, "type"))) continue;

				int size = ParseMaxSize(GetStringProperty(entry, "sizes"));
				bool maskable = GetStringProperty(entry, "purpose").Contains("maskable", StringComparison.OrdinalIgnoreCase);
				icons.Add(new(url, size, 1500 + Math.Min(size, 512) - (maskable ? 1 : 0)));
			}
			return icons.OrderByDescending(icon => icon.Score).ToList().AsReadOnly();
		}
		catch (JsonException)
		{
			// The page can still supply icons when its optional manifest is malformed.
			return [];
		}
	}

	public static IReadOnlyList<IconCandidate> GetFallbackIcons(Uri baseUri) =>
	[
		new(new Uri(baseUri, "/apple-touch-icon.png"), DefaultTouchIconSize, 500),
		new(new Uri(baseUri, "/favicon.ico"), 0, 100)
	];

	public static int ParseMaxSize(string sizesText)
	{
		int maximum = 0;
		foreach (string size in sizesText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			int separator = size.AsSpan().IndexOfAny('x', 'X');
			if (separator > 0 && int.TryParse(size.AsSpan(0, separator), out int width) &&
				int.TryParse(size.AsSpan(separator + 1), out int height))
				maximum = Math.Max(maximum, Math.Min(width, height));
		}
		return maximum;
	}

	private static Uri? ResolveHttpUri(Uri baseUri, string href) =>
		!string.IsNullOrWhiteSpace(href) && Uri.TryCreate(baseUri, href, out var url) && url.Scheme is "http" or "https"
			? url : null;

	private static bool IsUnsupportedIcon(Uri url, string mediaType) =>
		mediaType.Contains("svg", StringComparison.OrdinalIgnoreCase) ||
		url.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

	private static IEnumerable<Dictionary<string, string>> ReadLinks(string html)
	{
		foreach (Match tag in HtmlLinkTagRegex.GetRegex().Matches(html))
		{
			var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (Match attribute in HtmlAttributeRegex.GetRegex().Matches(tag.Value))
			{
				var groups = attribute.Groups;
				var value = groups[2].Success ? groups[2] : groups[3].Success ? groups[3] : groups[4];
				attributes.TryAdd(groups[1].Value, value.Value);
			}
			yield return attributes;
		}
	}

	private static string GetStringProperty(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
