using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Media.Lyrics;

public static partial class LyricsDocumentParser
{
	public const int MinimumLineCount = 4;
	public static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(3);
	public static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(1.5);
	public static readonly TimeSpan MaxTailGap = TimeSpan.FromSeconds(20);
	public static readonly TimeSpan EndTimeTolerance = TimeSpan.FromSeconds(3);
	public static readonly TimeSpan ArtistSearchDurationTolerance = TimeSpan.FromSeconds(2);

	public static LyricSheet? ParseLrc(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return null;

		var lines = new List<LyricLine>();
		var timestamps = new List<TimeSpan>();
		TimeSpan offset = TimeSpan.Zero;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.Trim();
			Match offsetTag = LyricsOffsetRegex.GetRegex().Match(line);
			if (offsetTag.Success)
			{
				if (long.TryParse(offsetTag.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long milliseconds))
					offset = TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, -60000L, 60000L));
				continue;
			}

			timestamps.Clear();
			int start = 0;
			while (BracketedLyricsTimestampRegex.GetRegex().Match(line, start) is { Success: true } timestamp)
			{
				timestamps.Add(ParseTimestamp(timestamp));
				start = timestamp.Index + timestamp.Length;
			}
			if (timestamps.Count == 0)
				continue;

			string lyric = line[start..];
			if (lyric.Contains('<'))
				lyric = LyricsTimestampRegex.GetRegex().Replace(lyric, "").Replace("  ", " ");
			lyric = lyric.Trim();
			foreach (TimeSpan at in timestamps)
				lines.Add(new LyricLine(at, lyric));
		}
		if (lines.Count == 0)
			return null;

		// The last offset tag applies to the whole file, including earlier lines.
		foreach (LyricLine line in lines)
			line.At = line.At < offset ? TimeSpan.Zero : line.At - offset;
		return new LyricSheet(lines.OrderBy(line => line.At).ToArray(), true);
	}

	private static TimeSpan ParseTimestamp(Match match)
	{
		int minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
		int seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
		string fraction = match.Groups[3].Value;
		int milliseconds = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(3, '0'), CultureInfo.InvariantCulture);
		return new TimeSpan(0, 0, minutes, seconds, milliseconds);
	}

	public static LyricSheet? ParseJson(string? json) => ReadDocument(json, ParseTrack);

	private static LyricSheet? ReadDocument(string? json, Func<JsonElement, LyricSheet?> select)
	{
		if (string.IsNullOrWhiteSpace(json))
			return null;
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			return select(document.RootElement);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string? ReadString(JsonElement track, string key) =>
		track.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

	private static LyricSheet? ParseTrack(JsonElement track)
	{
		if (track.ValueKind != JsonValueKind.Object ||
			(track.TryGetProperty("instrumental", out JsonElement instrumental) && instrumental.ValueKind == JsonValueKind.True))
			return null;

		if (ParseLrc(ReadString(track, "syncedLyrics")) is { } synced)
			return synced;
		string? plain = ReadString(track, "plainLyrics");
		if (string.IsNullOrWhiteSpace(plain))
			return null;

		var lines = plain.Split('\n').Select(line => new LyricLine(TimeSpan.Zero, line.Trim()));
		return new LyricSheet(lines.ToArray(), false);
	}

	public static TimeSpan PreferTimestamp(TimeSpan candidate, TimeSpan fallback) =>
		candidate > TimeSpan.Zero && fallback > TimeSpan.Zero && (candidate - fallback).Duration() < TimestampTolerance
			? candidate : fallback;

	public static bool IsUsable([NotNullWhen(true)] LyricSheet? sheet) =>
		sheet is not null && sheet.Lines.Count(line => line.Text.Length > 0) >= MinimumLineCount;

	public static bool HasEnoughLines([NotNullWhen(true)] LyricSheet? sheet) => sheet is { Synced: true } && IsUsable(sheet);

	public static TimeSpan GetTailGap(LyricSheet sheet, TimeSpan duration)
	{
		if (duration <= TimeSpan.Zero)
			return TimeSpan.Zero;
		LyricLine? last = sheet.Lines.LastOrDefault(line => line.Text.Length > 0);
		return duration - (last?.At ?? TimeSpan.Zero);
	}

	public static bool IsOverrun(LyricSheet sheet, TimeSpan duration) => GetTailGap(sheet, duration) > MaxTailGap;

	public static bool CoversDuration([NotNullWhen(true)] LyricSheet? sheet, TimeSpan duration)
	{
		if (!HasEnoughLines(sheet))
			return false;
		if (duration <= TimeSpan.Zero)
			return true;
		LyricLine? last = sheet.Lines.LastOrDefault(line => line.Text.Length > 0);
		return last is null || last.At <= duration + EndTimeTolerance;
	}

	private static bool MatchesTitle(JsonElement track, string title) => track.ValueKind == JsonValueKind.Object &&
		(title.Length == 0 || (ReadString(track, "trackName") is string name && TitlesMatch(name, title)));

	private static double? DurationDifference(JsonElement track, TimeSpan duration) =>
		track.TryGetProperty("duration", out JsonElement seconds) && seconds.ValueKind == JsonValueKind.Number
			? Math.Abs(seconds.GetDouble() - duration.TotalSeconds) : null;

	public static LyricSheet? SelectByDuration(string? json, TimeSpan duration, string title = "") => ReadDocument(json, root =>
	{
		if (root.ValueKind != JsonValueKind.Array)
			return null;

		LyricSheet? best = null;
		double bestDifference = double.MaxValue;
		double bestTail = double.MaxValue;
		foreach (JsonElement track in root.EnumerateArray())
		{
			if (!MatchesTitle(track, title))
				continue;
			LyricSheet? sheet = ParseTrack(track);
			if (!CoversDuration(sheet, duration))
				continue;
			if (duration <= TimeSpan.Zero)
				return sheet;
			if (DurationDifference(track, duration) is not double difference || difference > DurationTolerance.TotalSeconds)
				continue;

			// Prefer the shortest tail. Within half a second, prefer the closer track length.
			double tail = GetTailGap(sheet, duration).TotalSeconds;
			if (tail > bestTail + 0.5 || (Math.Abs(tail - bestTail) <= 0.5 && difference >= bestDifference))
				continue;
			best = sheet;
			bestTail = tail;
			bestDifference = difference;
		}
		return best;
	});

	public static LyricSheet? SelectByArtistAndTitle(string? json, string title, string artist, TimeSpan duration)
	{
		if (string.IsNullOrWhiteSpace(json) || duration <= TimeSpan.Zero)
			return null;

		// Existing callers pass artist first, then track title. Keep the original parameter names for named calls.
		string expectedArtist = FoldForComparison(TrimArtistNoise(title));
		string expectedTrack = FoldForComparison(RemoveCredits(artist));
		if (expectedArtist.Length == 0 || expectedTrack.Length == 0)
			return null;

		LyricSheet? MatchTrack(JsonElement track)
		{
			if (track.ValueKind != JsonValueKind.Object ||
				ReadString(track, "trackName") is not string name || FoldForComparison(RemoveCredits(name)) != expectedTrack ||
				ReadString(track, "artistName") is not string performer || FoldForComparison(TrimArtistNoise(performer)) != expectedArtist ||
				DurationDifference(track, duration) is not double difference || difference > ArtistSearchDurationTolerance.TotalSeconds)
				return null;

			LyricSheet? sheet = ParseTrack(track);
			return CoversDuration(sheet, duration) && !IsOverrun(sheet, duration) ? sheet : null;
		}

		return ReadDocument(json, root =>
		{
			if (root.ValueKind != JsonValueKind.Array)
				return MatchTrack(root);
			foreach (JsonElement track in root.EnumerateArray())
			{
				if (MatchTrack(track) is { } sheet)
					return sheet;
			}
			return null;
		});
	}

	public static LyricSheet StripTimestamps(LyricSheet sheet)
	{
		if (!sheet.Synced)
			return sheet;
		var lines = sheet.Lines.Select(line => new LyricLine(TimeSpan.Zero, line.Text));
		return new LyricSheet(lines.ToList().AsReadOnly(), false);
	}

	public static LyricSheet? SelectByTitle(string? json, string title) => ReadDocument(json, root =>
	{
		// A single result comes from a direct lookup. Only search arrays need title matching.
		if (root.ValueKind == JsonValueKind.Object)
		{
			LyricSheet? direct = ParseTrack(root);
			return IsUsable(direct) ? StripTimestamps(direct) : null;
		}
		if (root.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement track in root.EnumerateArray())
			{
				if (MatchesTitle(track, title) && ParseTrack(track) is { } sheet && IsUsable(sheet))
					return StripTimestamps(sheet);
			}
		}
		return null;
	});

	// Parsed tracks publish a new line collection for each version. Keep the index only as long as that collection.
	private static readonly ConditionalWeakTable<IReadOnlyList<LyricLine>, int[]> NonEmptyLines = new();

	private static int[] IndexNonEmptyLines(IReadOnlyList<LyricLine> lines)
	{
		var indices = new List<int>(lines.Count);
		for (int i = 0; i < lines.Count; i++)
			if (lines[i].Text.Length > 0) indices.Add(i);
		return indices.ToArray();
	}

	public static int GetLineIndex(LyricSheet sheet, TimeSpan position, TimeSpan duration)
	{
		if (sheet.Synced)
			return sheet.FindLineIndex(position);
		if (duration <= TimeSpan.Zero)
			return -1;

		var nonEmpty = NonEmptyLines.GetValue(sheet.Lines, IndexNonEmptyLines);
		if (nonEmpty.Length == 0)
			return -1;
		double progress = (position.TotalSeconds - duration.TotalSeconds * 0.06) / (duration.TotalSeconds * 0.88);
		return nonEmpty[Math.Min(nonEmpty.Length - 1, (int)(Math.Clamp(progress, 0, 1) * nonEmpty.Length))];
	}
}
