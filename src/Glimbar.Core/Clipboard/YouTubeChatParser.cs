using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Glimbar.Core.Integrations;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Clipboard;

public static class YouTubeChatParser
{
	public const string LiveChatApiUrl = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?prettyPrint=false";

	public static string BuildLiveChatUrl(string videoId)
	{
		return "https://www.youtube.com/live_chat?is_popout=1&v=" + videoId;
	}

	public static YouTubeTarget? ParseChatTarget(string channelOrUrl)
	{
		string target = channelOrUrl.Trim();
		if (target.Length == 0 || target.Contains(' '))
		{
			return null;
		}
		if (!target.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) && !target.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
		{
			if (target.Contains('/') || (target.Contains('.') && !target.StartsWith('@')))
			{
				return null;
			}
			string handle = (target.StartsWith('@') ? target : ("@" + target));
			if (!MentionHandleRegex.GetRegex().IsMatch(handle))
			{
				return null;
			}
			return new YouTubeTarget(null, "https://www.youtube.com/" + handle + "/live");
		}
		int hostStart = target.IndexOf("youtu", StringComparison.OrdinalIgnoreCase);
		string hostAndPath = target.Substring(hostStart);
		int firstSlash = hostAndPath.IndexOf('/');
		if (firstSlash < 0)
		{
			return null;
		}
		string host = hostAndPath.Substring(0, firstSlash).ToLowerInvariant();
		string pathAndQuery = hostAndPath.Substring(firstSlash + 1);
		string query = (pathAndQuery.Contains('?') ? pathAndQuery.Substring(pathAndQuery.IndexOf('?') + 1) : "");
		string[] segments = pathAndQuery.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
		if (host.StartsWith("youtu.be", StringComparison.Ordinal))
		{
			if (segments.Length == 0 || !YouTubeVideoIdAnchoredRegex.GetRegex().IsMatch(segments[0]))
			{
				return null;
			}
			return new YouTubeTarget(segments[0], null);
		}
		if (segments.Length != 0 && segments[0] == "watch")
		{
			string[] parameters = query.Split('&');
			foreach (string parameter in parameters)
			{
				if (parameter.StartsWith("v=", StringComparison.Ordinal) && YouTubeVideoIdAnchoredRegex.GetRegex().IsMatch(parameter.Substring(2)))
				{
					return new YouTubeTarget(parameter.Substring(2), null);
				}
			}
			return null;
		}
		if (segments.Length > 1 && segments[0] == "live" && YouTubeVideoIdAnchoredRegex.GetRegex().IsMatch(segments[1]))
		{
			return new YouTubeTarget(segments[1], null);
		}
		if (segments.Length != 0 && segments[0].StartsWith('@') && MentionHandleRegex.GetRegex().IsMatch(segments[0]))
		{
			return new YouTubeTarget(null, "https://www.youtube.com/" + segments[0] + "/live");
		}
		if (segments.Length > 1 && segments[0] is "channel" or "c" or "user" && ExtensionIdRegex.GetRegex().IsMatch(segments[1]))
		{
			return new YouTubeTarget(null, $"https://www.youtube.com/{segments[0]}/{segments[1]}/live");
		}
		return null;
	}

	public static string? ExtractCanonicalVideoId(string html)
	{
		Match match = YouTubeCanonicalLinkRegex.GetRegex().Match(html);
		if (!match.Success)
		{
			return null;
		}
		return match.Groups[1].Value;
	}

	public static YouTubeSession? ParseInitialSession(string html, DateTimeOffset fallbackTimestamp)
	{
		string? text = ExtractJsonObject(html, "ytInitialData");
		if (text == null)
		{
			return null;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(text);
			if (!jsonDocument.RootElement.TryGetProperty("contents", out var value) || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("liveChatRenderer", out var value2) || value2.ValueKind != JsonValueKind.Object)
			{
				return null;
			}
			string? text2 = ReadHeaderContinuation(value2) ?? ReadContinuation(value2).Continuation;
			if (text2 == null)
			{
				return null;
			}
			Match match = YouTubeClientVersionRegex.GetRegex().Match(html);
			Match match2 = YouTubeApiKeyRegex.GetRegex().Match(html);
			return new YouTubeSession(text2, match.Success ? match.Groups[1].Value : "2.20260930.01.00", match2.Success ? match2.Groups[1].Value : "", ReadChatMessages(value2, fallbackTimestamp));
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return null;
		}
	}

	public static string BuildPollRequestJson(string clientVersion, string continuation)
	{
		return JsonSerializer.Serialize(new Dictionary<string, object>
		{
			["context"] = new Dictionary<string, object>
			{
				["client"] = new Dictionary<string, string>
				{
					["clientName"] = "WEB",
					["clientVersion"] = clientVersion,
					["hl"] = "en"
				}
			},
			["continuation"] = continuation
		});
	}

	public static YouTubePoll ParsePollResponse(string json, DateTimeOffset fallbackTimestamp)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object ||
				!jsonDocument.RootElement.TryGetProperty("continuationContents", out var continuationContents) ||
				continuationContents.ValueKind != JsonValueKind.Object ||
				!continuationContents.TryGetProperty("liveChatContinuation", out var liveChatContinuation) ||
				liveChatContinuation.ValueKind != JsonValueKind.Object)
			{
				return YouTubePoll.Empty;
			}
			var (continuation, timeoutMs) = ReadContinuation(liveChatContinuation);
			return new YouTubePoll(ReadChatMessages(liveChatContinuation, fallbackTimestamp), continuation, timeoutMs,
				ReadDeletedItemIds(liveChatContinuation));
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return YouTubePoll.Empty;
		}
	}

	private static List<string> ReadDeletedItemIds(JsonElement continuation)
	{
		var deleted = new List<string>();
		if (!continuation.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
			return deleted;
		foreach (JsonElement action in actions.EnumerateArray())
		{
			if (action.ValueKind == JsonValueKind.Object && action.TryGetProperty("markChatItemAsDeletedAction", out var deletion) &&
				deletion.ValueKind == JsonValueKind.Object && deletion.TryGetProperty("targetItemId", out var target) &&
				target.ValueKind == JsonValueKind.String && target.GetString() is string id)
				deleted.Add(id);
		}
		return deleted;
	}

	private static string? ReadHeaderContinuation(JsonElement continuation)
	{
		if (!continuation.TryGetProperty("header", out var header) ||
			!header.TryGetProperty("liveChatHeaderRenderer", out var headerRenderer) ||
			!headerRenderer.TryGetProperty("viewSelector", out var viewSelector) ||
			!viewSelector.TryGetProperty("sortFilterSubMenuRenderer", out var sortMenu) ||
			!sortMenu.TryGetProperty("subMenuItems", out var menuItems) ||
			menuItems.ValueKind != JsonValueKind.Array || menuItems.GetArrayLength() < 2)
		{
			return null;
		}
		if (!menuItems[menuItems.GetArrayLength() - 1].TryGetProperty("continuation", out var lastItemContinuation) ||
			!lastItemContinuation.TryGetProperty("reloadContinuationData", out var reloadData) ||
			!reloadData.TryGetProperty("continuation", out var continuationText))
		{
			return null;
		}
		return continuationText.GetString();
	}

	private static (string? Continuation, int TimeoutMs) ReadContinuation(JsonElement continuation)
	{
		if (!continuation.TryGetProperty("continuations", out var continuations) || continuations.ValueKind != JsonValueKind.Array)
		{
			return (Continuation: null, TimeoutMs: 0);
		}
		string[] continuationTypes =
		{
			"invalidationContinuationData",
			"timedContinuationData",
			"reloadContinuationData"
		};
		foreach (JsonElement entry in continuations.EnumerateArray())
		{
			foreach (string propertyName in continuationTypes)
			{
				if (entry.TryGetProperty(propertyName, out var data) && data.TryGetProperty("continuation", out var continuationText))
				{
					int timeoutMs = data.TryGetProperty("timeoutMs", out var timeoutElement) && timeoutElement.TryGetInt32(out var parsedTimeoutMs)
						? parsedTimeoutMs : 0;
					return (Continuation: continuationText.GetString(), TimeoutMs: timeoutMs);
				}
			}
		}
		return (Continuation: null, TimeoutMs: 0);
	}

	private static List<ChatMessage> ReadChatMessages(JsonElement continuation, DateTimeOffset fallbackTimestamp)
	{
		var messages = new List<ChatMessage>();
		if (!continuation.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
			return messages;
		foreach (JsonElement action in actions.EnumerateArray())
		{
			if (action.ValueKind != JsonValueKind.Object || !action.TryGetProperty("addChatItemAction", out var add) ||
				add.ValueKind != JsonValueKind.Object || !add.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object)
				continue;
			try
			{
				if (item.TryGetProperty("liveChatTextMessageRenderer", out var text))
					messages.Add(ReadChatMessage(text, fallbackTimestamp, ""));
				else if (item.TryGetProperty("liveChatPaidMessageRenderer", out var paid))
					messages.Add(ReadChatMessage(paid, fallbackTimestamp, ReadSimpleText(paid, "purchaseAmountText")));
				else if (item.TryGetProperty("liveChatMembershipItemRenderer", out var membership))
					messages.Add(ReadChatMessage(membership, fallbackTimestamp, "", ReadRichText(membership, "headerSubtext")));
			}
			catch (InvalidOperationException)
			{
				// A renderer with an unexpected JSON value type must not discard the rest of the poll.
				continue;
			}
		}
		return messages;
	}

	private static ChatMessage ReadChatMessage(JsonElement renderer, DateTimeOffset fallbackTimestamp, string amount, string fallbackText = "")
	{
		string messageId = renderer.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "" : "";
		string messageText = ReadRichText(renderer, "message");
		DateTimeOffset timestamp = fallbackTimestamp;
		if (renderer.TryGetProperty("timestampUsec", out var timestampElement) && timestampElement.ValueKind == JsonValueKind.String &&
			long.TryParse(timestampElement.GetString(), CultureInfo.InvariantCulture, out var timestampMicroseconds))
		{
			timestamp = UnixTimeConverter.FromUnixMillisecondsOrFallback(timestampMicroseconds / 1000, fallbackTimestamp);
		}
		return new ChatMessage(ChatPlatform.YouTube, messageId, ReadSimpleText(renderer, "authorName"),
			messageText.Length > 0 ? messageText : fallbackText, 0u, timestamp, amount, "");
	}

	private static string ReadSimpleText(JsonElement element, string propertyName)
	{
		if (!element.TryGetProperty(propertyName, out var content) || !content.TryGetProperty("simpleText", out var simpleText))
		{
			return "";
		}
		return simpleText.GetString() ?? "";
	}

	private static string ReadRichText(JsonElement element, string propertyName)
	{
		if (!element.TryGetProperty(propertyName, out var content))
		{
			return "";
		}
		if (content.TryGetProperty("simpleText", out var simpleText))
		{
			return simpleText.GetString() ?? "";
		}
		if (!content.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array)
		{
			return "";
		}
		StringBuilder builder = new StringBuilder();
		foreach (JsonElement run in runs.EnumerateArray())
		{
			if (run.TryGetProperty("text", out var runText))
			{
				builder.Append(runText.GetString());
			}
			else
			{
				if (!run.TryGetProperty("emoji", out var emoji))
				{
					continue;
				}
				string shortcut = ((emoji.TryGetProperty("shortcuts", out var shortcuts) && shortcuts.ValueKind == JsonValueKind.Array && shortcuts.GetArrayLength() > 0) ? (shortcuts[0].GetString() ?? "") : "");
				string emojiId = (emoji.TryGetProperty("emojiId", out var idProperty) ? (idProperty.GetString() ?? "") : "");
				int idLength = emojiId.Length;
				bool useEmojiId = idLength > 0 && idLength <= 16 && !emojiId.Contains('/');
				string displayText = (useEmojiId ? emojiId : shortcut);
				if (displayText.Length == 0)
				{
					continue;
				}
				if (!useEmojiId && builder.Length > 0)
				{
					if (builder[builder.Length - 1] != ' ')
					{
						builder.Append(' ');
					}
				}
				builder.Append(displayText);
			}
		}
		return builder.ToString().Trim();
	}

	private static string? ExtractJsonObject(string json, string marker)
	{
		int markerIndex = json.IndexOf(marker, StringComparison.Ordinal);
		if (markerIndex < 0)
		{
			return null;
		}
		int objectStart = json.IndexOf('{', markerIndex);
		if (objectStart < 0)
		{
			return null;
		}
		int depth = 0;
		bool inString = false;
		for (int index = objectStart; index < json.Length; index++)
		{
			char character = json[index];
			if (inString)
			{
				switch (character)
				{
					case '\\':
						index++;
						break;
					case '"':
						inString = false;
						break;
				}
				continue;
			}
			switch (character)
			{
				case '"':
					inString = true;
					break;
				case '{':
					depth++;
					break;
				case '}':
					if (--depth == 0)
					{
						return json.Substring(objectStart, index + 1 - objectStart);
					}
					break;
			}
		}
		return null;
	}
}
