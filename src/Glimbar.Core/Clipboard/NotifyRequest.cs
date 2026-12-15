using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Glimbar.Core.Clipboard;

public sealed record NotifyRequest
{
	public string Title { get; set; }

	public string Body { get; set; }

	public int Seconds { get; set; }

	public const int MaxTitleLength = 60;

	public const int MaxBodyLength = 160;

	public const int DefaultTimeoutSeconds = 5;

	public const int MaxTimeoutSeconds = 30;

	public NotifyRequest(string title, string body, int seconds)
	{
		this.Title = title;
		this.Body = body;
		this.Seconds = seconds;

	}

	public static NotifyRequest? FromFields(IReadOnlyDictionary<string, string> fields)
	{
		fields.TryGetValue("title", out string? title);
		fields.TryGetValue("body", out string? body);
		fields.TryGetValue("seconds", out string? seconds);
		return Create(title, body, seconds);
	}

	public static NotifyRequest? ParseJson(string json)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			JsonElement root = jsonDocument.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return null;
			string? Read(string key) => root.TryGetProperty(key, out JsonElement value) ? value.ToString() : null;
			return Create(Read("title"), Read("body"), Read("seconds"));
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static NotifyRequest? Create(string? title, string? body, string? timeoutSeconds)
	{
		string displayTitle = TruncateSingleLine(title, MaxTitleLength);
		string displayBody = TruncateSingleLine(body, MaxBodyLength);
		if (displayTitle.Length == 0 && displayBody.Length == 0)
		{
			return null;
		}
		if (displayTitle.Length == 0)
		{
			displayTitle = displayBody;
			displayBody = "";
		}
		int durationSeconds = (int.TryParse(timeoutSeconds, out var requestedSeconds) ? Math.Clamp(requestedSeconds, 1, MaxTimeoutSeconds) : DefaultTimeoutSeconds);
		return new NotifyRequest(displayTitle, displayBody, durationSeconds);
	}

	private static string TruncateSingleLine(string? text, int maxLength)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return "";
		}
		string singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
		if (singleLine.Length > maxLength)
		{
			return singleLine.Substring(0, maxLength);
		}
		return singleLine;
	}

	public void Deconstruct(out string title, out string body, out int seconds)
	{
		title = Title;
		body = Body;
		seconds = Seconds;
	}
}
