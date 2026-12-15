using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class BracketAnnotationRegex
{
	private const string Pattern = "\\s*[\\(\\[][^\\(\\)\\[\\]]*[\\)\\]]";
	private const RegexOptions Options = RegexOptions.CultureInvariant;
	private const int MatchTimeoutMilliseconds = 100;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: MatchTimeoutMilliseconds)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = SourceGenerated();

	internal static Regex GetRegex() => s_regex;
}
