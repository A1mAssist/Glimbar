using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class TickerSymbolRegex
{
	private const string Pattern = "^[A-Z0-9^][A-Z0-9.\\-=^]{0,11}([<>][0-9]+(\\.[0-9]+)?)?$";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
