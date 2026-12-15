using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class ProductionCreditPrefixRegex
{
	private const string Pattern = "^\\s*[\\(\\[]\\s*(with|from|prod\\.?)\\s";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
	private const int MatchTimeoutMilliseconds = 100;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: MatchTimeoutMilliseconds)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = SourceGenerated();

	internal static Regex GetRegex() => s_regex;
}
