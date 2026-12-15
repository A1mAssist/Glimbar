using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class IrcNicknameRegex
{
	private const string Pattern = "\\A[a-z0-9_]{1,25}\\z";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
