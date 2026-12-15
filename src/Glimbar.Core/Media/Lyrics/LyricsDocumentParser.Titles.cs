using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Media.Lyrics;

public static partial class LyricsDocumentParser
{
	private const int MaxTitleLength = 300;
	private static readonly string[] TitleSeparators = [" - ", " – ", " — "];
	private static readonly string[] FeatureMarkers = [" ft. ", " ft ", " feat. ", " feat ", " featuring "];
	private static readonly string[] ArtistSeparators =
		[", ", " & ", "; ", " / ", " feat. ", " feat ", " ft. ", " ft ", " featuring ", " x ", " with "];

	private static string RemoveCredits(string title) => RemoveAnnotations(LimitTitle(title), FeaturingCreditPrefixRegex.GetRegex());

	private static string LimitTitle(string title) => title.Length > MaxTitleLength ? title[..MaxTitleLength] : title;

	private static string RemoveAnnotations(string title, Regex annotation)
	{
		try
		{
			return BracketAnnotationRegex.GetRegex().Replace(title, match =>
				annotation.IsMatch(match.Value) || ProductionCreditPrefixRegex.GetRegex().IsMatch(match.Value) ? "" : match.Value);
		}
		catch (RegexMatchTimeoutException)
		{
			return title;
		}
	}

	public static string CleanTitle(string title) => TrimVersionSuffix(StripNoise(title));

	private static string StripNoise(string title)
	{
		title = LimitTitle(title).Trim();
		int pipe = title.IndexOf(" | ", StringComparison.Ordinal);
		if (pipe > 0)
			title = title[..pipe];
		string withoutSuffix = YouTubeTitleSuffixRegex.GetRegex().Replace(title, "");
		if (pipe > 0 || withoutSuffix.Length != title.Length)
			title = TrackNumberPrefixRegex.GetRegex().Replace(withoutSuffix, "");

		title = RemoveAnnotations(title, TrackMetadataKeywordRegex.GetRegex());
		foreach (string marker in FeatureMarkers)
		{
			int start = title.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
			if (start > 0)
			{
				var separator = FindSeparator(title[start..], false);
				title = separator is { } next ? title.Remove(start, next.At) : title[..start];
			}
		}
		return title.Trim();
	}

	private static string TrimVersionSuffix(string title)
	{
		while (FindSeparator(title, true) is { } separator)
		{
			string suffix = title[(separator.At + separator.Length)..].Trim();
			if (!IsVersionTag(suffix) && !AudioVersionTagRegex.GetRegex().IsMatch(suffix))
				break;
			title = title[..separator.At].TrimEnd();
		}
		return title;
	}

	private static (int At, int Length)? FindSeparator(string text, bool fromEnd)
	{
		(int At, int Length)? best = null;
		foreach (string separator in TitleSeparators)
		{
			int at = fromEnd ? text.LastIndexOf(separator, StringComparison.Ordinal) : text.IndexOf(separator, StringComparison.Ordinal);
			if (at > 0 && (best is null || (fromEnd ? at > best.Value.At : at < best.Value.At)))
				best = (at, separator.Length);
		}
		return best;
	}

	public static bool TitlesMatch(string left, string right)
	{
		string normalized = FoldForComparison(CleanTitle(left));
		return normalized.Length > 0 && normalized == FoldForComparison(CleanTitle(right));
	}

	private static string FoldForComparison(string text)
	{
		var key = new StringBuilder(text.Length);
		foreach (char character in text)
		{
			if (char.IsLetterOrDigit(character))
				key.Append(char.ToLowerInvariant(character));
		}
		return key.ToString();
	}

	public static bool IsVersionTag(string text)
	{
		text = text.Trim();
		if (text.Length is 0 or > 80)
			return false;
		try
		{
			return TitleQualifierRegex.GetRegex().IsMatch(text);
		}
		catch (RegexMatchTimeoutException)
		{
			return false;
		}
	}

	public static string TrimArtistNoise(string title)
	{
		string artist = StripTopicSuffix(title.Trim());
		int end = artist.Length;
		foreach (string marker in ArtistSeparators)
		{
			var comparison = marker == " x " ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
			int at = artist.IndexOf(marker, comparison);
			if (at > 0 && at < end)
				end = at;
		}
		return artist[..end].Trim();
	}

	private const string TopicSuffix = " - Topic";

	public static bool IsVevoTitle(string text) => text.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase) ||
		text.EndsWith(TopicSuffix, StringComparison.OrdinalIgnoreCase);

	private static string StripTopicSuffix(string text) =>
		text.EndsWith(TopicSuffix, StringComparison.OrdinalIgnoreCase) ? text[..^TopicSuffix.Length].Trim() : text;

	public static (string Artist, string Title) ParseArtistAndTitle(string artist, string title)
	{
		string cleaned = StripNoise(title);
		if (FindSeparator(cleaned, false) is { } separator && separator.At + separator.Length < cleaned.Length)
		{
			string track = cleaned[(separator.At + separator.Length)..];
			string firstPart = FindSeparator(track, false) is { } next ? track[..next.At] : track;
			if (!IsVersionTag(firstPart))
				return (cleaned[..separator.At].Trim(), CleanTitle(track));
		}
		return (StripTopicSuffix(artist), TrimVersionSuffix(cleaned));
	}

	public static IReadOnlyList<LyricsQuery> BuildQueries(string artist, string title, string album)
	{
		artist = artist.Trim();
		title = title.Trim();
		album = album.Trim();
		string cleaned = CleanTitle(title);
		string lead = TrimArtistNoise(artist);
		var (parsedArtist, parsedTitle) = ParseArtistAndTitle(artist, title);
		var queries = new List<LyricsQuery>();

		void AddSearch(string performer, string track, string form) =>
			queries.Add(new LyricsQuery(LyricsQueryKind.Search, performer, track, "", form, performer.Length == 0 ? track : ""));

		void AddParsedTitle()
		{
			queries.Add(new LyricsQuery(LyricsQueryKind.Get, parsedArtist, parsedTitle, "", "artist from the title"));
			AddSearch(parsedArtist, parsedTitle, "artist from the title");
		}

		bool preferParsed = IsVevoTitle(artist);
		if (preferParsed)
			AddParsedTitle();
		queries.Add(new LyricsQuery(LyricsQueryKind.Get, artist, title, album, "as reported"));
		queries.Add(new LyricsQuery(LyricsQueryKind.Get, artist, cleaned, album, "tidied title"));
		AddSearch(artist, cleaned, "search");
		AddSearch(lead, cleaned, "lead artist");
		if (!preferParsed)
			AddParsedTitle();
		queries.Add(new LyricsQuery(LyricsQueryKind.Anywhere, "", $"{lead} {cleaned}".Trim(), "", "keywords", cleaned));
		return queries.Where(query => query.IsAskable).DistinctBy(query => query.GetDeduplicationKey()).ToArray();
	}
}
