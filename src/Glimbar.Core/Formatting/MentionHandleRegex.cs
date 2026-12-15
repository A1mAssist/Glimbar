using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class MentionHandleRegex
{
	private const string Pattern = "\\A@[\\p{L}\\p{N}._-]{1,100}\\z";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
