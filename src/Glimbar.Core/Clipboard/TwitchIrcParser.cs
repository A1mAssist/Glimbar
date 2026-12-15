using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Glimbar.Core.Formatting;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public static class TwitchIrcParser
{
	public const string IrcWebSocketUrl = "wss://irc-ws.chat.twitch.tv:443";
	private static readonly string[] ChannelPathPrefixes = ["popout", "moderator", "embed", "u"];

	public static string? ParseChannelName(string channelOrUrl)
	{
		const string host = "twitch.tv/";
		string channel = channelOrUrl.Trim().TrimStart('#');
		int hostIndex = channel.IndexOf(host, StringComparison.OrdinalIgnoreCase);
		if (hostIndex >= 0)
		{
			string path = channel[(hostIndex + host.Length)..].Split('?', '#')[0];
			string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
			int index = 0;
			while (index < parts.Length - 1 && ChannelPathPrefixes.Contains(parts[index], StringComparer.OrdinalIgnoreCase))
				index++;
			channel = parts.Length == 0 ? "" : parts[index];
		}
		else if (channel.Contains('/') || channel.Contains('.'))
			return null;

		channel = channel.ToLowerInvariant();
		return IrcNicknameRegex.GetRegex().IsMatch(channel) ? channel : null;
	}

	public static IReadOnlyList<string> BuildJoinCommands(string channel, int guestNumber) => Array.AsReadOnly<string>(
	[
		"CAP REQ :twitch.tv/tags twitch.tv/commands",
		"PASS SCHMOOPIIE",
		$"NICK justinfan{guestNumber}",
		$"JOIN #{channel}"
	]);

	public static string BuildPongReply(string pingLine) => "PONG" + pingLine[4..];

	public static TwitchLine ParseLine(string line, DateTimeOffset fallbackTimestamp)
	{
		if (line.StartsWith("PING", StringComparison.Ordinal))
			return new TwitchLine(TwitchLineKind.Ping);

		var tags = new Dictionary<string, string>(StringComparer.Ordinal);
		if (line.StartsWith('@'))
		{
			int end = line.IndexOf(' ');
			if (end < 0)
				return default;
			foreach (string tag in line[1..end].Split(';'))
			{
				int separator = tag.IndexOf('=');
				if (separator > 0)
					tags[tag[..separator]] = UnescapeTagValue(tag[(separator + 1)..]);
			}
			line = line[(end + 1)..];
		}

		string prefix = "";
		if (line.StartsWith(':'))
		{
			int end = line.IndexOf(' ');
			if (end < 0)
				return default;
			prefix = line[1..end];
			line = line[(end + 1)..];
		}

		int trailing = line.IndexOf(" :", StringComparison.Ordinal);
		string text = trailing < 0 ? "" : line[(trailing + 2)..];
		int commandEnd = line.IndexOf(' ');
		string command = commandEnd < 0 ? line : line[..commandEnd];
		switch (command)
		{
			case "CLEARCHAT":
				return text.Length == 0 ? new TwitchLine(TwitchLineKind.ClearAll)
					: new TwitchLine(TwitchLineKind.ClearUser, null, text.ToLowerInvariant());
			case "ROOMSTATE":
				return new TwitchLine(TwitchLineKind.Joined);
			case "RECONNECT":
				return new TwitchLine(TwitchLineKind.Reconnect);
			case "CLEARMSG":
				return new TwitchLine(TwitchLineKind.Delete, null, tags.GetValueOrDefault("target-msg-id", ""));
			case "NOTICE":
				return new TwitchLine(TwitchLineKind.Notice, null, text);
			case "PRIVMSG":
				if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal))
					text = text[8..].TrimEnd('\u0001');
				string bits = tags.GetValueOrDefault("bits", "");
				string amount = bits.Length > 0 ? $"{bits} bits" : "";
				return new TwitchLine(TwitchLineKind.Message, CreateMessage(tags, prefix, text, fallbackTimestamp, amount));
			case "USERNOTICE":
				string notice = tags.GetValueOrDefault("system-msg", "");
				if (notice.Length > 0)
					text = text.Length == 0 ? notice : $"{notice} · {text}";
				return text.Length == 0 ? default : new TwitchLine(TwitchLineKind.Message, CreateMessage(tags, prefix, text, fallbackTimestamp, ""));
			default:
				return default;
		}
	}

	private static ChatMessage CreateMessage(Dictionary<string, string> tags, string prefix, string message, DateTimeOffset fallbackTimestamp, string amount)
	{
		string login = tags.GetValueOrDefault("login", prefix.Split('!')[0]).ToLowerInvariant();
		string author = tags.GetValueOrDefault("display-name", "");
		string color = tags.GetValueOrDefault("color", "");
		uint rgb = color.Length == 7 && uint.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint parsed) ? parsed : 0;
		DateTimeOffset timestamp = tags.TryGetValue("tmi-sent-ts", out string? sent) && long.TryParse(sent, CultureInfo.InvariantCulture, out long milliseconds)
			? UnixTimeConverter.FromUnixMillisecondsOrFallback(milliseconds, fallbackTimestamp) : fallbackTimestamp;
		return new ChatMessage(ChatPlatform.Twitch, tags.GetValueOrDefault("id", ""), author.Length == 0 ? login : author, message, rgb, timestamp, amount, login);
	}

	private static string UnescapeTagValue(string value)
	{
		if (!value.Contains('\\'))
		{
			return value;
		}
		StringBuilder stringBuilder = new StringBuilder(value.Length);
		for (int index = 0; index < value.Length; index++)
		{
			if (value[index] != '\\' || index + 1 >= value.Length)
			{
				stringBuilder.Append(value[index]);
				continue;
			}
			char character = value[++index];
			stringBuilder.Append(character switch
			{
				's' => ' ',
				':' => ';',
				'r' => '\r',
				'n' => '\n',
				_ => character,
			});
		}
		return stringBuilder.ToString();
	}
}
