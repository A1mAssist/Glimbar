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

	public static IEnumerable<T> SearchByRelevance<T>(IEnumerable<T> apps, Func<T, string> getName, string searchText, Func<T, string?>? path = null)
	{
		string query = searchText.Trim();
		if (query.Length == 0)
		{
			return Array.Empty<T>();
		}

		int Rank(T app)
		{
			string name = getName(app);
			if (StartsWithIgnoreCase(name, query)
				|| (path is not null && GetExecutableStem(path(app))?.StartsWith(query, StringComparison.OrdinalIgnoreCase) == true)
				|| MatchesAcronym(name, query))
			{
				return 0;
			}
			if (MatchesAllTokenPrefixes(Tokenize(name), query))
			{
				return 1;
			}
			return ContainsIgnoreCase(name, query) ? 2 : -1;
		}

		return apps.Select(app => (App: app, Rank: Rank(app)))
			.Where(match => match.Rank >= 0)
			.OrderBy(match => match.Rank)
			.ThenBy(match => getName(match.App), StringComparer.CurrentCultureIgnoreCase)
			.Select(match => match.App);
	}

	public static string? GetExecutableStem(string? path)
	{
		if (string.IsNullOrEmpty(path) || path.Contains('!'))
		{
			return null;
		}
		string fileName = path.Substring(path.LastIndexOfAny(new char[2] { '\\', '/' }) + 1);
		if (fileName.Length <= 4 || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return fileName.Substring(0, fileName.Length - 4);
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

	public static IEnumerable<string> Tokenize(string name)
	{
		return from token in name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SelectMany((string input) => TokenSeparator.Split(input))
			   where token.Length > 0
			   select token;
	}

	public static bool MatchesAllTokenPrefixes(IEnumerable<string> tokens, string query)
	{
		IReadOnlyCollection<string> nameTokens = (tokens as IReadOnlyCollection<string>) ?? tokens.ToList();
		return Tokenize(query).All((string prefix) => nameTokens.Any((string token) => StartsWithIgnoreCase(token, prefix)));
	}

	private static bool MatchesAcronym(string name, string token)
	{
		if (token.Length >= 2 && !token.Any(char.IsWhiteSpace))
		{
			return StartsWithIgnoreCase(BuildAcronym(name), token);
		}
		return false;
	}

	public static bool ContainsIgnoreCase(string text, string value)
	{
		if (!text.Contains(value, StringComparison.CurrentCultureIgnoreCase))
		{
			return text.Contains(value, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public static bool StartsWithIgnoreCase(string text, string prefix)
	{
		if (!text.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
		{
			return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}
}
