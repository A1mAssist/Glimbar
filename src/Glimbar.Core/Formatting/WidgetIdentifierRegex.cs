using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class WidgetIdentifierRegex
{
	private const string Pattern = "^[a-z0-9][a-z0-9_-]{1,17}$";
	private const RegexOptions Options = RegexOptions.None;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
