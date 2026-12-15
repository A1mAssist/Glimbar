using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static partial class TrackMetadataKeywordRegex
{
	private const string Pattern = "\\b(official|video|audio|lyrics?|visuali[sz]er|music|mv|hd|4k|hq|feat|ft|featuring|remaster(ed)?|explicit|clean|deluxe|bonus|edit(ion)?|version|mono|stereo|live|remix|mix|acoustic|demo|extended|soundtrack|ost)\\b";
	private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
	private const int MatchTimeoutMilliseconds = 100;

	[GeneratedRegex(Pattern, Options, matchTimeoutMilliseconds: MatchTimeoutMilliseconds)]
	private static partial Regex SourceGenerated();

	private static readonly Regex s_regex = SourceGenerated();

	internal static Regex GetRegex() => s_regex;
}
