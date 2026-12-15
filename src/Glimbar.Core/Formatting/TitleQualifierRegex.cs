using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class TitleQualifierRegex
{
	private const string Pattern = "^(?:.*\\bremaster(?:ed)?\\b.*|.*\\b(?:version|edit|edition|mix|remix)|live(?:\\s+(?:at|from|in|on)\\s.*|\\s+\\d{4})?|(?:taken\\s+)?from\\s+(?:the\\s+)?(?:[\"“'].*|.*\\b(?:motion\\s+picture|film|movie|soundtrack|series|musical|album)\\b.*)|bonus\\s+track|\\d{4}\\s+(?:mono|stereo|mix))$";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
	private const int MatchTimeoutMilliseconds = 100;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: MatchTimeoutMilliseconds)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = SourceGenerated();

	internal static Regex GetRegex() => s_regex;
}
