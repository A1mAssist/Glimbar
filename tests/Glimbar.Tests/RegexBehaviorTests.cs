using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Tests;

public sealed class RegexBehaviorTests
{
	private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
	private static readonly Assembly CoreAssembly = typeof(DatePartFormatter).Assembly;

	public static IEnumerable<object[]> Definitions
	{
		get
		{
			yield return new object[]
			{
				"AudioVersionTagRegex",
				"^(?:mono|stereo|acoustic|demo|explicit|clean)$",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HexColorRegex",
				"^#?[0-9A-Fa-f]{6}$",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HtmlOpenTagRegex",
				"<html(\\s[^>]*)?>",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"FeaturingCreditPrefixRegex",
				"^\\s*[\\(\\[]\\s*(feat|ft|featuring)\\b",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100),
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"LyricsTimestampRegex",
				"<\\d{1,3}:\\d{1,2}(?:[.:]\\d{1,3})?>",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"MentionHandleRegex",
				"\\A@[\\p{L}\\p{N}._-]{1,100}\\z",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"BracketedLyricsTimestampRegex",
				"\\G\\[(\\d{1,3}):(\\d{1,2})(?:[.:](\\d{1,3}))?\\]",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0", "1", "2", "3" },
			};
			yield return new object[]
			{
				"ExtensionIdRegex",
				"\\A[A-Za-z0-9_-]{1,100}\\z",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HttpUrlRegex",
				"https://[^\\s<>\"'\\\\)\\]]+",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"YouTubeApiKeyRegex",
				"\"INNERTUBE_API_KEY\":\"([^\"]+)\"",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"TickerSymbolRegex",
				"^[A-Z0-9^][A-Z0-9.\\-=^]{0,11}([<>][0-9]+(\\.[0-9]+)?)?$",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0", "1", "2" },
			};
			yield return new object[]
			{
				"TrackMetadataKeywordRegex",
				"\\b(official|video|audio|lyrics?|visuali[sz]er|music|mv|hd|4k|hq|feat|ft|featuring|remaster(ed)?|explicit|clean|deluxe|bonus|edit(ion)?|version|mono|stereo|live|remix|mix|acoustic|demo|extended|soundtrack|ost)\\b",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100),
				new[] { "0", "1", "2", "3" },
			};
			yield return new object[]
			{
				"IrcNicknameRegex",
				"\\A[a-z0-9_]{1,25}\\z",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HtmlAttributeRegex",
				"([a-zA-Z-]+)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0", "1", "2", "3", "4" },
			};
			yield return new object[]
			{
				"LyricsOffsetRegex",
				"^\\[offset:\\s*([+-]?\\d+)\\s*\\]$",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"BlackwellGpuRegex",
				"GeForce RTX 50\\d0\\b|\\bBlackwell\\b",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"SpecialIpv4AddressRegex",
				"(?<![\\d.])(?<kind>10\\.\\d{1,3}|192\\.168|169\\.254|172\\.(?:1[6-9]|2\\d|3[01])|100\\.(?:6[4-9]|[7-9]\\d|1[01]\\d|12[0-7]))\\.\\d{1,3}\\.\\d{1,3}(?![\\d.])",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0", "kind" },
			};
			yield return new object[]
			{
				"SquirrelAppFolderRegex",
				"^app-\\d+(\\.\\d+)*([-+][0-9A-Za-z.\\-]+)?$",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0", "1", "2" },
			};
			yield return new object[]
			{
				"HtmlHeadTagRegex",
				"<head(\\s[^>]*)?>",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"SquirrelPackageRegex",
				"^com\\.squirrel\\.(?<folder>[^.\\\\/:]+)\\.(?<program>[^.\\\\/:]+)$",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0", "folder", "program" },
			};
			yield return new object[]
			{
				"WindowsUserProfilePathRegex",
				"(?<before>[a-z]:[\\\\/]{1,2}Users[\\\\/]{1,2})(?!(?:Public|Default|All Users)\\b)[^\\\\/:*?\"<>|\\r\\n]+",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0", "before" },
			};
			yield return new object[]
			{
				"DoctypeRegex",
				"<!doctype[^>]*>",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"TitleQualifierRegex",
				"^(?:.*\\bremaster(?:ed)?\\b.*|.*\\b(?:version|edit|edition|mix|remix)|live(?:\\s+(?:at|from|in|on)\\s.*|\\s+\\d{4})?|(?:taken\\s+)?from\\s+(?:the\\s+)?(?:[\"“'].*|.*\\b(?:motion\\s+picture|film|movie|soundtrack|series|musical|album)\\b.*)|bonus\\s+track|\\d{4}\\s+(?:mono|stereo|mix))$",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100),
				new[] { "0" },
			};
			yield return new object[]
			{
				"ShortLinkPathRegex",
				"(?<=://[^\\s/]+)/s/[^\\s\"]+",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HexLikeTokenRegex",
				"(?<![a-z])[a-p]{32}(?![a-z])",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"BracketAnnotationRegex",
				"\\s*[\\(\\[][^\\(\\)\\[\\]]*[\\)\\]]",
				RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100),
				new[] { "0" },
			};
			yield return new object[]
			{
				"EmailAddressRegex",
				"[\\w.+-]+@[\\w-]+(?:\\.[\\w-]+)+",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"WidgetIdentifierRegex",
				"^[a-z0-9][a-z0-9_-]{1,17}$",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"TrackNumberPrefixRegex",
				"^\\(\\d{1,4}\\)\\s+",
				RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"AppUserModelIdRegex",
				"[A-Za-z0-9][A-Za-z0-9.\\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\\-_]*",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"ProductionCreditPrefixRegex",
				"^\\s*[\\(\\[]\\s*(with|from|prod\\.?)\\s",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100),
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"Ipv6AddressRegex",
				"(?<![\\w:])(?:fe80|f[cd][0-9a-f]{2}|2[0-9a-f]{3})(?::[0-9a-f]{0,4}){3,7}(?:%\\w+)?(?![\\w:])",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"YouTubeCanonicalLinkRegex",
				"<link rel=\"canonical\" href=\"https://www\\.youtube\\.com/watch\\?v=([A-Za-z0-9_-]{11})\"",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"YouTubeClientVersionRegex",
				"\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"([^\"]+)\"",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"YouTubeTitleSuffixRegex",
				"\\s+[-–—]\\s+YouTube(\\s+Music)?$",
				RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, DefaultMatchTimeout,
				new[] { "0", "1" },
			};
			yield return new object[]
			{
				"YouTubeVideoIdAnchoredRegex",
				"\\A[A-Za-z0-9_-]{11}\\z",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"HtmlLinkTagRegex",
				"<link\\b[^>]*>",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"YouTubeVideoIdRegex",
				"^[A-Za-z0-9_-]{11}$",
				RegexOptions.None, DefaultMatchTimeout,
				new[] { "0" },
			};
			yield return new object[]
			{
				"ProcessStartArgumentRegex",
				"--processStart(AndWait)?[=\\s]+(?:\"(?<quoted>[^\"]+)\"|(?<bare>\\S+))",
				RegexOptions.IgnoreCase, DefaultMatchTimeout,
				new[] { "0", "1", "quoted", "bare" },
			};
		}
	}

	[Theory]
	[MemberData(nameof(Definitions))]
	public void Definitions_PreservePatternOptionsTimeoutCapturesAndInstanceReuse(
		string generatedType,
		string pattern,
		RegexOptions options,
		TimeSpan matchTimeout,
		string[] groupNames)
	{
		Regex regex = GetRegex(generatedType);

		Assert.Equal(pattern, regex.ToString());
		Assert.Equal(options, regex.Options);
		Assert.Equal(matchTimeout, regex.MatchTimeout);
		Assert.Equal(groupNames, regex.GetGroupNames());
		Assert.Equal(Enumerable.Range(0, groupNames.Length), regex.GetGroupNumbers());
		for (int i = 0; i < groupNames.Length; i++)
		{
			Assert.Equal(i, regex.GroupNumberFromName(groupNames[i]));
		}

		Assert.Same(regex, GetRegex(generatedType));
	}

	[Theory]
	[InlineData("href=\"value\"", "href", "value", "", "")]
	[InlineData("id='player'", "id", "", "player", "")]
	[InlineData("class=player", "class", "", "", "player")]
	public void HtmlAttributeRegex_PreservesEachValueCapture(
		string input, string name, string doubleQuoted, string singleQuoted, string unquoted)
	{
		Match match = GetRegex("HtmlAttributeRegex").Match(input);

		Assert.True(match.Success);
		Assert.Equal(name, match.Groups[1].Value);
		Assert.Equal(doubleQuoted, match.Groups[2].Value);
		Assert.Equal(singleQuoted, match.Groups[3].Value);
		Assert.Equal(unquoted, match.Groups[4].Value);
	}

	[Fact]
	public void VideoIdRegexes_KeepTheirDistinctEndAnchorBehavior()
	{
		Assert.Matches(GetRegex("YouTubeVideoIdRegex"), "abcdefghijk\n");
		Assert.DoesNotMatch(GetRegex("YouTubeVideoIdAnchoredRegex"), "abcdefghijk\n");
	}

	[Fact]
	public void BracketedTimestampRegex_UsesTheRequestedStartPositionForGAnchor()
	{
		Regex regex = GetRegex("BracketedLyricsTimestampRegex");

		Assert.False(regex.Match("x[123:45]", 0).Success);
		Match match = regex.Match("x[123:45]", 1);
		Assert.True(match.Success);
		Assert.Equal("123", match.Groups[1].Value);
		Assert.Equal("45", match.Groups[2].Value);
	}

	[Fact]
	public void NamedCaptures_PreserveTheirNamesAndValues()
	{
		Match package = GetRegex("SquirrelPackageRegex").Match("com.squirrel.App.Player");
		Assert.True(package.Success);
		Assert.Equal("App", package.Groups["folder"].Value);
		Assert.Equal("Player", package.Groups["program"].Value);

		Match address = GetRegex("SpecialIpv4AddressRegex").Match("10.12.3.4");
		Assert.True(address.Success);
		Assert.Equal("10.12", address.Groups["kind"].Value);

		Match profile = GetRegex("WindowsUserProfilePathRegex").Match(@"C:\Users\Ada\AppData");
		Assert.True(profile.Success);
		Assert.Equal(@"C:\Users\", profile.Groups["before"].Value);
		Assert.Equal(@"C:\Users\Ada", profile.Value);
		Assert.DoesNotMatch(GetRegex("WindowsUserProfilePathRegex"), @"C:\Users\Public");
	}

	[Fact]
	public void ProcessStartRegex_UsesTheMatchingNamedAlternative()
	{
		Regex regex = GetRegex("ProcessStartArgumentRegex");
		Match quoted = regex.Match("--processStart=\"C:\\Program Files\\App.exe\"");
		Assert.True(quoted.Success);
		Assert.Equal("C:\\Program Files\\App.exe", quoted.Groups["quoted"].Value);
		Assert.False(quoted.Groups["bare"].Success);

		Match bare = regex.Match("--processStartAndWait=App.exe");
		Assert.True(bare.Success);
		Assert.Equal("App.exe", bare.Groups["bare"].Value);
		Assert.False(bare.Groups["quoted"].Success);
	}

	[Fact]
	public void DefaultTimeoutCompatibility_UsesGeneratedRegexWhenInfiniteAndHonorsFiniteTimeouts()
	{
		const string pattern = "^(?<value>[a-z]+)$";
		const RegexOptions options = RegexOptions.IgnoreCase;
		var generated = new Regex(pattern, options, Regex.InfiniteMatchTimeout);
		MethodInfo preserve = GetType("RegexDefaultMatchTimeout").GetMethod("Preserve", StaticNonPublic)!;

		Regex infinite = (Regex)preserve.Invoke(null, new object[]
		{
			pattern, options, generated, Regex.InfiniteMatchTimeout,
		})!;
		Assert.Same(generated, infinite);

		TimeSpan configuredTimeout = TimeSpan.FromMilliseconds(37);
		Regex configured = (Regex)preserve.Invoke(null, new object[]
		{
			pattern, options, generated, configuredTimeout,
		})!;
		Assert.NotSame(generated, configured);
		Assert.Equal(configuredTimeout, configured.MatchTimeout);
		Assert.Equal(pattern, configured.ToString());
		Assert.Equal(options, configured.Options);
		Assert.Equal("ABC", configured.Match("ABC").Groups["value"].Value);
	}

	private static Regex GetRegex(string typeName)
	{
		MethodInfo? method = GetType(typeName).GetMethod("GetRegex", StaticNonPublic);
		Assert.NotNull(method);
		return Assert.IsAssignableFrom<Regex>(method!.Invoke(null, null));
	}

	private static Type GetType(string typeName)
	{
		Type? type = CoreAssembly.GetType($"Glimbar.Core.Formatting.{typeName}");
		Assert.NotNull(type);
		return type!;
	}

	private static TimeSpan DefaultMatchTimeout =>
		AppContext.GetData("REGEX_DEFAULT_MATCH_TIMEOUT") is TimeSpan timeout
			? timeout
			: Regex.InfiniteMatchTimeout;
}
