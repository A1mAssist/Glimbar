using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class HexColorRegex
{
	private const string Pattern = "^#?[0-9A-Fa-f]{6}$";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
