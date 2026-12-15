using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class BracketedLyricsTimestampRegex
{
	private const string Pattern = "\\G\\[(\\d{1,3}):(\\d{1,2})(?:[.:](\\d{1,3}))?\\]";
	private const RegexOptions Options = RegexOptions.CultureInvariant;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
