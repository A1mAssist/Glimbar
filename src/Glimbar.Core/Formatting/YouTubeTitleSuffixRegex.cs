using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class YouTubeTitleSuffixRegex
{
	private const string Pattern = "\\s+[-–—]\\s+YouTube(\\s+Music)?$";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
