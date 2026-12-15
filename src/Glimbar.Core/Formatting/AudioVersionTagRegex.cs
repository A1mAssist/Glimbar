using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class AudioVersionTagRegex
{
	private const string Pattern = "^(?:mono|stereo|acoustic|demo|explicit|clean)$";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
