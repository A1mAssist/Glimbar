using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class SquirrelPackageRegex
{
	private const string Pattern = "^com\\.squirrel\\.(?<folder>[^.\\\\/:]+)\\.(?<program>[^.\\\\/:]+)$";
	private const RegexOptions Options = RegexOptions.IgnoreCase;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: -1)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = RegexDefaultMatchTimeout.Preserve(
		Pattern, Options, SourceGenerated(), RegexDefaultMatchTimeout.Value);

	internal static Regex GetRegex() => s_regex;
}
