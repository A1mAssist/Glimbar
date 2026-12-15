using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class HtmlLinkTagRegex
{
	private const string Pattern = "<link\\b[^>]*>";
	private const RegexOptions Options = RegexOptions.IgnoreCase;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
