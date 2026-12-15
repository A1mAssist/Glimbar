using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.UiSupport;

public sealed record TilePayload
{
	public string Id { get; set; }
	public string Title { get; set; }
	public string Value { get; set; }
	public string Detail { get; set; }
	public float? Progress { get; set; }
	public TileState State { get; set; }
	public int TtlSeconds { get; set; }
	public bool Notify { get; set; }
	public bool Remove { get; set; }

	public const int MaximumIdLength = 32;
	public const int MaximumTitleLength = 24;
	public const int MaximumValueLength = 18;
	public const int MaximumDetailLength = 60;
	public const int DefaultTtlSeconds = 600;
	public const int MaximumTtlSeconds = 86400;

	public TilePayload(string id, string title, string value, string detail, float? progress,
		TileState state, int ttlSeconds, bool notify, bool remove)
	{
		Id = id;
		Title = title;
		Value = value;
		Detail = detail;
		Progress = progress;
		State = state;
		TtlSeconds = ttlSeconds;
		Notify = notify;
		Remove = remove;
	}

	public static TilePayload? FromFields(IReadOnlyDictionary<string, string> fields) =>
		ParseFields(key => fields.TryGetValue(key, out var value) ? value : null);

	public static TilePayload? FromJson(string json)
	{
		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return null;

			return ParseFields(key => root.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null
				? value.ToString()
				: null);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static TilePayload? ParseFields(Func<string, string?> field)
	{
		string? id = NormalizeSlug(field("id"));
		if (id is null)
			return null;

		bool remove = IsTruthy(field("remove"));
		string title = SanitizeText(field("title"), MaximumTitleLength);
		string value = SanitizeText(field("value"), MaximumValueLength);
		string detail = SanitizeText(field("detail"), MaximumDetailLength);
		if (!remove && title.Length == 0 && value.Length == 0)
			return null;
		if (title.Length == 0)
			title = id;

		float? progress = ParseProgress(field("progress"));
		TileState state = ParseState(field("state"));
		int ttlSeconds = int.TryParse(field("ttl"), out int ttl)
			? Math.Clamp(ttl, 1, MaximumTtlSeconds)
			: DefaultTtlSeconds;
		return new TilePayload(id, title, value, detail, progress, state, ttlSeconds, IsTruthy(field("notify")), remove);
	}

	private static TileState ParseState(string? state) => state?.Trim().ToLowerInvariant() switch
	{
		"good" or "pass" or "passing" or "green" or "ok" => TileState.Good,
		"warn" or "warning" or "yellow" or "amber" => TileState.Warn,
		"bad" or "fail" or "failing" or "error" or "red" => TileState.Bad,
		_ => TileState.Neutral
	};

	private static float? ParseProgress(string? text)
	{
		if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float progress) || !float.IsFinite(progress))
			return null;

		return Math.Clamp(progress > 1f ? progress / 100f : progress, 0f, 1f);
	}

	private static string? NormalizeSlug(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return null;

		string id = value.Trim().ToLowerInvariant();
		if (id.Length > MaximumIdLength)
			id = id[..MaximumIdLength];

		foreach (char character in id)
		{
			if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '.' or '_'))
				return null;
		}
		return id;
	}

	private static bool IsTruthy(string? value) =>
		value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);

	private static string SanitizeText(string? text, int maxLength)
	{
		if (string.IsNullOrWhiteSpace(text))
			return "";

		string clean = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
		if (clean.Length <= maxLength) return clean;
		int end = 0;
		while (end < maxLength)
		{
			int next = end + StringInfo.GetNextTextElementLength(clean.AsSpan(end));
			if (next > maxLength) break;
			end = next;
		}
		return clean[..end];
	}

	public void Deconstruct(
		out string id,
		out string title,
		out string value,
		out string detail,
		out float? progress,
		out TileState state,
		out int ttlSeconds,
		out bool notify,
		out bool remove)
	{
		id = Id;
		title = Title;
		value = Value;
		detail = Detail;
		progress = Progress;
		state = State;
		ttlSeconds = TtlSeconds;
		notify = Notify;
		remove = Remove;
	}
}
