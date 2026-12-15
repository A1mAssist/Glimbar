using System;
using System.Text.RegularExpressions;

namespace Glimbar.Core.Formatting;

internal static class RegexDefaultMatchTimeout
{
	internal static readonly TimeSpan Value =
		AppContext.GetData("REGEX_DEFAULT_MATCH_TIMEOUT") is TimeSpan timeout
			? timeout
			: Regex.InfiniteMatchTimeout;

	internal static Regex Preserve(
		string pattern,
		RegexOptions options,
		Regex generatedRegex,
		TimeSpan defaultMatchTimeout) =>
		defaultMatchTimeout == Regex.InfiniteMatchTimeout
			? generatedRegex
			: new Regex(pattern, options, defaultMatchTimeout);
}
