using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class AppUserModelIdRegex
{
	private const string Pattern = "[A-Za-z0-9][A-Za-z0-9.\\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\\-_]*";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
