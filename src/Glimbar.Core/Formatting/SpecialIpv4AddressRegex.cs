using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class SpecialIpv4AddressRegex
{
	private const string Pattern = "(?<![\\d.])(?<kind>10\\.\\d{1,3}|192\\.168|169\\.254|172\\.(?:1[6-9]|2\\d|3[01])|100\\.(?:6[4-9]|[7-9]\\d|1[01]\\d|12[0-7]))\\.\\d{1,3}\\.\\d{1,3}(?![\\d.])";
	private const RegexOptions Options = RegexOptions.CultureInvariant;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
