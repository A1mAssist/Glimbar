using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Glimbar.Core.Taskbar.Model;

public enum WindowsStartPinKind
{
	PackagedApp,
	DesktopAppLink,
	DesktopAppId,
	SecondaryTile
}

public sealed record WindowsStartPinReference(WindowsStartPinKind Kind, string Value, string? DisplayName = null);

public static class WindowsStartMenuPinLayout
{
	private const string _edgeAppIdPrefix = "Microsoft.MicrosoftEdge";
	private const string _pinUrlArgument = "--pin-url=";

	public static IReadOnlyList<WindowsStartPinReference> Parse(string json)
	{
		if (json.AsSpan().TrimStart().StartsWith("<"))
			return ParseWindows10Layout(json);

		using JsonDocument document = JsonDocument.Parse(json);
		if (document.RootElement.ValueKind != JsonValueKind.Object ||
			!TryGetProperty(document.RootElement, "pinnedList", out JsonElement pinnedList) ||
			pinnedList.ValueKind != JsonValueKind.Array)
			throw new JsonException("The exported Windows Start layout does not contain a pinnedList array.");

		List<WindowsStartPinReference> pins = new(pinnedList.GetArrayLength());
		foreach (JsonElement item in pinnedList.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.Object)
				continue;

			if (ReadNonEmptyString(item, "packagedAppId") is { } packagedAppId)
				pins.Add(new WindowsStartPinReference(WindowsStartPinKind.PackagedApp, packagedAppId));
			else if (ReadNonEmptyString(item, "desktopAppLink") is { } desktopAppLink)
				pins.Add(new WindowsStartPinReference(WindowsStartPinKind.DesktopAppLink, desktopAppLink));
			else if (ReadNonEmptyString(item, "desktopAppId") is { } desktopAppId)
				pins.Add(new WindowsStartPinReference(WindowsStartPinKind.DesktopAppId, desktopAppId));
			else if (TryReadSafeSecondaryTile(item, out WindowsStartPinReference? secondaryTile))
				pins.Add(secondaryTile!);
		}
		return pins.AsReadOnly();
	}

	private static IReadOnlyList<WindowsStartPinReference> ParseWindows10Layout(string xml)
	{
		try
		{
			using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
			{
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				MaxCharactersInDocument = 4 * 1024 * 1024
			});
			XDocument document = XDocument.Load(reader);
			XNamespace layout = "http://schemas.microsoft.com/Start/2014/FullDefaultLayout";
			XNamespace start = "http://schemas.microsoft.com/Start/2014/StartLayout";
			XElement? startLayout = document.Descendants(layout + "StartLayout").FirstOrDefault();
			if (document.Root?.Name.LocalName != "LayoutModificationTemplate" || startLayout == null)
				throw new JsonException("The exported Windows Start layout does not contain a StartLayout element.");

			List<WindowsStartPinReference> pins = new();
			foreach (XElement tile in startLayout.Descendants())
			{
				if (tile.Name == start + "Tile" && tile.Attribute("AppUserModelID")?.Value.Trim() is { Length: > 0 } app)
					pins.Add(new(WindowsStartPinKind.PackagedApp, app));
				else if (tile.Name == start + "DesktopApplicationTile")
				{
					if (tile.Attribute("DesktopApplicationLinkPath")?.Value.Trim() is { Length: > 0 } link)
						pins.Add(new(WindowsStartPinKind.DesktopAppLink, link));
					else if (tile.Attribute("DesktopApplicationID")?.Value.Trim() is { Length: > 0 } id)
						pins.Add(new(WindowsStartPinKind.DesktopAppId, id));
				}
				else if (tile.Name == start + "SecondaryTile")
				{
					if (TryCreateSafeSecondaryTile(
						ReadNonEmptyAttribute(tile, "AppUserModelID"),
						ReadNonEmptyAttribute(tile, "Arguments"),
						ReadNonEmptyAttribute(tile, "DisplayName"),
						out WindowsStartPinReference? secondaryTile))
						pins.Add(secondaryTile!);
				}
			}
			return pins.AsReadOnly();
		}
		catch (XmlException exception)
		{
			throw new JsonException("Invalid Windows Start layout XML.", exception);
		}
	}

	private static bool TryReadSafeSecondaryTile(JsonElement item, out WindowsStartPinReference? pin)
	{
		pin = null;
		if (!TryGetProperty(item, "secondaryTile", out JsonElement tile) || tile.ValueKind != JsonValueKind.Object)
			return false;

		return TryCreateSafeSecondaryTile(
			ReadNonEmptyString(tile, "packagedAppId"),
			ReadNonEmptyString(tile, "arguments"),
			ReadNonEmptyString(tile, "displayName"),
			out pin);
	}

	private static bool TryCreateSafeSecondaryTile(string? appId, string? arguments, string? displayName, out WindowsStartPinReference? pin)
	{
		pin = null;
		if (appId is not { Length: > 0 } ||
			!appId.StartsWith(_edgeAppIdPrefix, StringComparison.OrdinalIgnoreCase) ||
			arguments is not { Length: > 0 } ||
			!TryReadSafeHttpUrl(arguments, out string? url))
			return false;

		pin = new WindowsStartPinReference(
			WindowsStartPinKind.SecondaryTile,
			url!,
			displayName is { Length: > 0 } ? displayName : null);
		return true;
	}

	private static bool TryReadSafeHttpUrl(string arguments, out string? url)
	{
		url = null;
		int argumentIndex = arguments.IndexOf(_pinUrlArgument, StringComparison.OrdinalIgnoreCase);
		if (argumentIndex < 0 || argumentIndex > 0 && !char.IsWhiteSpace(arguments[argumentIndex - 1]))
			return false;

		int valueStart = argumentIndex + _pinUrlArgument.Length;
		int valueEnd = valueStart;
		while (valueEnd < arguments.Length && !char.IsWhiteSpace(arguments[valueEnd]))
			valueEnd++;
		if (valueEnd == valueStart)
			return false;

		string candidate = arguments[valueStart..valueEnd];
		if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
			(uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
			string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || !uri.IsWellFormedOriginalString())
			return false;

		url = uri.AbsoluteUri;
		return true;
	}

	private static string? ReadNonEmptyString(JsonElement item, string propertyName) =>
		TryGetProperty(item, propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.String
			? value.GetString()?.Trim() is { Length: > 0 } text ? text : null
			: null;

	private static string? ReadNonEmptyAttribute(XElement element, string attributeName) =>
		element.Attribute(attributeName)?.Value.Trim() is { Length: > 0 } text ? text : null;

	private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
	{
		foreach (JsonProperty property in element.EnumerateObject())
		{
			if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
			{
				value = property.Value;
				return true;
			}
		}
		value = default;
		return false;
	}
}
