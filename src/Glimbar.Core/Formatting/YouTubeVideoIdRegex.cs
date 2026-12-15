using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class YouTubeVideoIdRegex
{
	private const string Pattern = "^[A-Za-z0-9_-]{11}$";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
