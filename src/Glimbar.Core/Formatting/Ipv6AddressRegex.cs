using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class Ipv6AddressRegex
{
	private const string Pattern = "(?<![\\w:])(?:fe80|f[cd][0-9a-f]{2}|2[0-9a-f]{3})(?::[0-9a-f]{0,4}){3,7}(?:%\\w+)?(?![\\w:])";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
