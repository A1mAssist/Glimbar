using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Glimbar.Core.Taskbar.Model;

public static partial class AppNameMatcher
{
	private const string TokenSeparatorPattern = "[^\\p{L}\\p{N}]+";
	private const RegexOptions TokenSeparatorOptions = RegexOptions.None;

	[GeneratedRegex(TokenSeparatorPattern, TokenSeparatorOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex TokenSeparatorSourceGenerated();

	private static readonly Regex TokenSeparator = TokenSeparatorSourceGenerated();

	public const int MinAcronymLength = 2;

	internal readonly record struct Entry<T>(T App, string Name, string? Stem, string Acronym, string[] Tokens);

	internal static IEnumerable<Entry<T>> Prepare<T>(IEnumerable<T> apps, Func<T, string> getName, Func<T, string?>? path)
	{
		foreach (T app in apps)
		{
			string name = getName(app);
			yield return new(app, name, GetExecutableStem(path?.Invoke(app)), BuildAcronym(name), Tokenize(name).ToArray());
		}
	}

	public static IEnumerable<T> SearchByRelevance<T>(IEnumerable<T> apps, Func<T, string> getName, string searchText, Func<T, string?>? path = null) =>
		SearchByRelevance(Prepare(apps, getName, path), searchText);

	internal static IEnumerable<T> SearchByRelevance<T>(IEnumerable<Entry<T>> apps, string searchText)
	{
		string query = searchText.Trim();
		if (query.Length == 0) return [];

		string[] prefixes = Tokenize(query).ToArray();
		bool acronym = query.Length >= MinAcronymLength && !query.Any(char.IsWhiteSpace);
		int Rank(Entry<T> entry)
		{
			if (StartsWithIgnoreCase(entry.Name, query)
				|| entry.Stem?.StartsWith(query, StringComparison.OrdinalIgnoreCase) == true
				|| (acronym && StartsWithIgnoreCase(entry.Acronym, query)))
				return 0;
			if (MatchesAllTokenPrefixes(entry.Tokens, prefixes)) return 1;
			return ContainsIgnoreCase(entry.Name, query) ? 2 : -1;
		}

		return apps.Select(entry => (entry.App, entry.Name, Rank: Rank(entry)))
			.Where(match => match.Rank >= 0)
			.OrderBy(match => match.Rank)
			.ThenBy(match => match.Name, StringComparer.CurrentCultureIgnoreCase)
			.Select(match => match.App);
	}

	public static string? GetExecutableStem(string? path)
	{
		if (string.IsNullOrEmpty(path) || path.Contains('!')) return null;
		var fileName = path.AsSpan()[(path.AsSpan().LastIndexOfAny('\\', '/') + 1)..];
		if (fileName.Length <= 4 || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
		return fileName[..^4].ToString();
	}

	public static string BuildAcronym(string name)
	{
		StringBuilder acronym = new StringBuilder();
		for (int index = 0; index < name.Length; index++)
		{
			char character = name[index];
			if (char.IsLetterOrDigit(character))
			{
				char previous = ((index > 0) ? name[index - 1] : ' ');
				if (!char.IsLetterOrDigit(previous) || (char.IsUpper(character) && char.IsLower(previous)))
				{
					acronym.Append(character);
				}
			}
		}
		return acronym.ToString();
	}

	public static IEnumerable<string> Tokenize(string name) => TokenSeparator.Split(name).Where(token => token.Length > 0);

	public static bool MatchesAllTokenPrefixes(IEnumerable<string> tokens, string query) =>
		MatchesAllTokenPrefixes(tokens as string[] ?? tokens.ToArray(), Tokenize(query).ToArray());

	internal static bool MatchesAllTokenPrefixes(ReadOnlySpan<string> tokens, ReadOnlySpan<string> prefixes)
	{
		foreach (string prefix in prefixes)
		{
			bool found = false;
			foreach (string token in tokens)
			{
				if (!StartsWithIgnoreCase(token, prefix)) continue;
				found = true;
				break;
			}
			if (!found) return false;
		}
		return true;
	}

	public static bool ContainsIgnoreCase(string text, string value) =>
		text.Contains(value, StringComparison.OrdinalIgnoreCase) || text.Contains(value, StringComparison.CurrentCultureIgnoreCase);

	public static bool StartsWithIgnoreCase(string text, string prefix) =>
		text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || text.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase);
}
