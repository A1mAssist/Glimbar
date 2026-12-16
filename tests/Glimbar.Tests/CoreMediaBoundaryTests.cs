using System.Text.Json;
using Glimbar.Core.Common;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;

namespace Glimbar.Tests;

public sealed class CoreMediaBoundaryTests
{
	private static readonly TimeSpan Duration = TimeSpan.FromSeconds(100);

	private static string Track(string marker, string last, double duration) => JsonSerializer.Serialize(new
	{
		trackName = "Song",
		artistName = "Band",
		duration,
		syncedLyrics = $"[00:00]{marker}\n[00:20]a\n[00:40]b\n[{last}]c\n[02:00]"
	});

	[Fact]
	public void OffsetAppliesToEarlierLinesAndTiedTimestampsRemainStable()
	{
		var sheet = LyricsDocumentParser.ParseLrc("[00:00.2][00:03.25]A <00:03> B\n[00:01]C\n[offset:1000]");
		Assert.NotNull(sheet);
		Assert.Equal(new[] { "A B", "C", "A B" }, sheet.Lines.Select(line => line.Text));
		Assert.Equal(new[] { 0d, 0d, 2.25 }, sheet.Lines.Select(line => line.At.TotalSeconds));
		Assert.Equal(1, sheet.FindLineIndex(TimeSpan.Zero));
	}

	[Fact]
	public void PlainFallbackPreservesBlankLinesAndSkipsThemDuringPlayback()
	{
		Assert.Null(LyricsDocumentParser.ParseJson("{"));
		Assert.Null(LyricsDocumentParser.ParseJson("""{"instrumental":true,"plainLyrics":"x"}"""));
		Assert.False(LyricsDocumentParser.CoversDuration(null, Duration));
		var sheet = LyricsDocumentParser.ParseJson("""{"syncedLyrics":null,"plainLyrics":"a\n\nb\nc\nd"}""");
		Assert.NotNull(sheet);
		Assert.False(sheet.Synced);
		Assert.True(LyricsDocumentParser.IsUsable(sheet));
		Assert.False(LyricsDocumentParser.HasEnoughLines(sheet));
		Assert.Equal(3, LyricsDocumentParser.GetLineIndex(sheet, Duration / 2, Duration));
		Assert.Equal(4, LyricsDocumentParser.GetLineIndex(sheet, Duration, Duration));
	}

	[Fact]
	public void UnsyncedLyricsReuseTheIndexAndFollowNewLineCollections()
	{
		var lines = Enumerable.Range(0, 20_001).Select(i => new LyricLine(TimeSpan.Zero, i % 2 == 0 ? "" : "歌词")).ToArray();
		var sheet = new LyricSheet(lines, false);
		Assert.Equal(1, LyricsDocumentParser.GetLineIndex(sheet, TimeSpan.Zero, Duration));
		Assert.Equal(19_999, LyricsDocumentParser.GetLineIndex(sheet, Duration, Duration));
		long before = GC.GetAllocatedBytesForCurrentThread();
		int sum = 0;
		for (int i = 0; i < 200; i++)
			sum += LyricsDocumentParser.GetLineIndex(sheet, TimeSpan.FromSeconds(i % 100), Duration);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.True(sum > 200);
		Assert.InRange(allocated, 0, 1024);
		sheet.Lines = [new(TimeSpan.Zero, "")];
		Assert.Equal(-1, LyricsDocumentParser.GetLineIndex(sheet, Duration, Duration));
		sheet.Lines = [new(TimeSpan.Zero, "next track")];
		Assert.Equal(0, LyricsDocumentParser.GetLineIndex(sheet, Duration, Duration));
	}

	[Theory]
	[InlineData("EURUSD=X>1.1", "EURUSD", 1.2, 1.0)]
	[InlineData("eurusd<1.1", "eurusd=x", 1.0, 1.2)]
	public void ExchangeAlertsFireOncePerCrossingWithEitherSymbolSpelling(string expression, string symbol, double hit, double reset)
	{
		var (alerts, symbols) = PriceAlert.Parse(expression);
		Assert.Equal("EURUSD=X", Assert.Single(CryptoQuoteSource.ParseSymbols(symbols).Yahoo));
		var armed = alerts.ToHashSet();
		List<string> Check(string name, double price) => PriceTicker.EvaluateAlerts(alerts, armed, [new Quote(name, price, 0)]);
		Assert.Empty(Check("GBPUSD", hit));
		Assert.Single(Check(symbol, hit));
		Assert.Empty(Check(symbol, hit));
		Assert.Empty(Check(symbol, reset));
		Assert.Single(Check(symbol, 1.1));
	}

	[Fact]
	public void SelectionPrefersShortTailThenDurationAndIgnoresUntitledMatches()
	{
		string candidates = $"[null,{{\"trackName\":null}},{Track("long", "01:32", 100)},{Track("short", "01:39", 103)},{Track("tie", "01:38.50", 101)},{Track("late", "01:44", 100)}]";
		Assert.Equal("tie", LyricsDocumentParser.SelectByDuration(candidates, Duration, "Song")?.Lines[0].Text);
		Assert.Equal("long", LyricsDocumentParser.SelectByDuration(candidates, TimeSpan.Zero, "Song")?.Lines[0].Text);
		Assert.Null(LyricsDocumentParser.SelectByTitle(candidates, "Other"));
		var plain = LyricsDocumentParser.SelectByTitle(Track("direct", "01:30", 100), "Other");
		Assert.NotNull(plain);
		Assert.False(plain.Synced);
		Assert.All(plain.Lines, line => Assert.Equal(TimeSpan.Zero, line.At));
	}

	[Fact]
	public void ArtistLookupKeepsCallerOrderAndInclusiveTolerance()
	{
		string track = Track("yes", "01:20", 102);
		Assert.NotNull(LyricsDocumentParser.SelectByArtistAndTitle(track, "Band - Topic", "Song (feat. Guest)", Duration));
		Assert.Null(LyricsDocumentParser.SelectByArtistAndTitle(track, "Song", "Band", Duration));
		Assert.Null(LyricsDocumentParser.SelectByArtistAndTitle(Track("no", "01:19", 100), "Band", "Song", Duration));
		Assert.Equal(("Band", "Song"), LyricsDocumentParser.ParseArtistAndTitle("Channel", "Band – Song - Live"));
		var queries = LyricsDocumentParser.BuildQueries("ChannelVEVO", "Band – Song - Live", "");
		Assert.Equal("get?artist_name=Band&track_name=Song&duration=100", queries[0].BuildUrl(Duration));
		Assert.Equal(queries.Count, queries.Select(query => query.BuildUrl(Duration)).Distinct().Count());
	}

	[Fact]
	public void ResumeWindowExcludesPausedTimeAndStabilizationUsesStrictTolerance()
	{
		static SessionFacts Playing(string id) => new(id, PlaybackState.Playing, true, true, true);
		DateTime start = DateTime.UnixEpoch;
		var history = PlayHistory.Empty.Update([Playing("a")], "", start)
			.Update([Playing("b")], "", start).Update([], "", start.AddSeconds(30));
		var resumed = history.Update([Playing("b")], "", start.AddHours(1));
		Assert.Equal("a", resumed.GetResumeAppId(start.AddHours(1).AddSeconds(59)));
		Assert.Empty(resumed.GetResumeAppId(start.AddHours(1).AddSeconds(60)));
		var clock = new TimestampStabilizer(5);
		Assert.Equal(100, clock.Stabilize(100, 10));
		Assert.Equal(110, clock.Stabilize(114, 10));
		Assert.Equal(125, clock.Stabilize(125, 10));
	}

	[Fact]
	public void DeviceFallbackDistinguishesMissingExclusionsAndStaleSignals()
	{
		var recent = new Dictionary<string, double> { ["out"] = 0, ["a"] = 1, ["b"] = 2 };
		var levels = new Dictionary<string, float> { ["a"] = .1f, ["b"] = .9f };
		Assert.Null(MicrophoneDetector.ChooseDevice("out", recent, levels, null, 2.9));
		Assert.Equal("a", MicrophoneDetector.ChooseDevice("out", recent, levels, "a", 3));
		Assert.Equal("b", MicrophoneDetector.ChooseDevice("out", recent, levels, null, 3));
		Assert.Equal("a", MicrophoneDetector.ChooseDevice("out", recent, levels, "b", 3, new HashSet<string> { "b" }));
		Assert.False(AudioDeviceFilter.IsUsbAudioDevice([@"PCI\x", @"HTREE\ROOT"]));
		Assert.True(AudioDeviceFilter.IsUsbAudioPath(@"{id}.SWD\x"));
		Assert.Equal("Path", GpuPreferenceReader.FindExecutable(["pkg!first", "Path"], "path", "pkg"));
		Assert.Null(GpuPreferenceReader.FindExecutable(["pkg!first"], "", ""));
	}

	[Fact]
	public void MissingZoneUsesFallbackOrKeepsOriginalOffset()
	{
		var unknown = new ClockCity("Unknown", "Glimbar/Unknown");
		var instant = DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(2));
		Assert.Null(TimeZoneCatalog.FindTimeZone(unknown));
		Assert.Equal(instant.Offset, TimeZoneCatalog.ConvertToCityTime(unknown, instant).Offset);
		Assert.Equal(TimeSpan.Zero, TimeZoneCatalog.ConvertToCityTime(unknown with { Fallback = "UTC" }, instant).Offset);
		Assert.Equal("?", LanguageTag.FromLanguageId(0).Language);
	}

	[Theory]
	[InlineData(0x00000804L, "中", "")]
	[InlineData(0x08040804L, "中", "")]
	[InlineData(0xE00E0804L, "中", "")]
	[InlineData(unchecked((long)0xFFFFFFFFE00E0804UL), "中", "")]
	[InlineData(0x00001004L, "中", "")]
	[InlineData(0x00000404L, "ZHO", "TW")]
	[InlineData(0x00000409L, "ENG", "US")]
	public void InputLanguageLabelsUseAMicrosoftStyleChineseGlyphForSimplifiedLayouts(long languageId,
		string language, string region)
	{
		Assert.Equal(new LanguageTag.LanguageTagValue(language, region), LanguageTag.FromLanguageId(languageId));
	}

	[Theory]
	[InlineData(true, "中")]
	[InlineData(false, "英")]
	public void SimplifiedChineseKeyboardLabelTracksTheMicrosoftPinyinInputMode(bool chinese, string label)
	{
		Assert.Equal(label, LanguageTag.FromLanguageId(0x08040804, chinese).Language);
	}

	[Theory]
	[InlineData(true, "中")]
	[InlineData(false, "英")]
	public void MicrosoftPinyinMarkerStaysCompactAndTracksTheExternalInputMode(bool chinese, string label)
	{
		var input = LanguageTag.FromLanguageId(0xE00E0804, chinese, isMicrosoftPinyin: true);
		Assert.Equal(label, input.Language);
		Assert.Equal("拼", input.InputMethod);
		Assert.True(input.IsCompact);
		Assert.True(input.IsInputModeKnown);
	}

	[Fact]
	public void UnknownChineseInputModeIsDistinctFromAKnownChineseMode()
	{
		var input = LanguageTag.FromLanguageId(0x08040804, null, isMicrosoftPinyin: true);
		Assert.False(input.IsInputModeKnown);
		Assert.True(input.IsCompact);
		Assert.Equal("拼", input.InputMethod);
		Assert.NotEqual(LanguageTag.FromLanguageId(0x08040804, true, isMicrosoftPinyin: true), input);
		Assert.True(LanguageTag.FromLanguageId(0x04090409, null).IsInputModeKnown);
	}

	[Fact]
	public void OnlySimplifiedChineseKeyboardIdentifiersUseCompactImeMode()
	{
		Assert.True(LanguageTag.IsSimplifiedChineseLayout(0x08040804));
		Assert.True(LanguageTag.IsSimplifiedChineseLayout(0xE00E0804));
		Assert.False(LanguageTag.IsSimplifiedChineseLayout(0x04090409));
		Assert.False(LanguageTag.IsSimplifiedChineseLayout(0x00000404));
	}

	[Fact]
	public void InputRegionIsOnlyShownWhenAnotherLoadedLayoutSharesTheLanguage()
	{
		const long chinese = 0x08040804, englishUs = 0x04090409, englishUk = 0x08090809, french = 0x040C040C;
		// Chinese IME plus a single English layout: "US" adds nothing to "ENG".
		Assert.False(LanguageTag.HasRegionDistinction(englishUs, [chinese, englishUs]));
		Assert.False(LanguageTag.HasRegionDistinction(englishUs, [englishUs]));
		// Two English regions can be told apart only by the second line.
		Assert.True(LanguageTag.HasRegionDistinction(englishUs, [chinese, englishUs, englishUk]));
		Assert.True(LanguageTag.HasRegionDistinction(englishUk, [englishUs, englishUk]));
		// Compact Chinese never uses a region line; an unrelated language does not force one.
		Assert.False(LanguageTag.HasRegionDistinction(chinese, [chinese, englishUs]));
		Assert.False(LanguageTag.HasRegionDistinction(englishUs, [englishUs, french]));
	}
}
