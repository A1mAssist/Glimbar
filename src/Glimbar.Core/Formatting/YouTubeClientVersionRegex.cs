using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class YouTubeClientVersionRegex
{
	private const string Pattern = "\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"([^\"]+)\"";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
