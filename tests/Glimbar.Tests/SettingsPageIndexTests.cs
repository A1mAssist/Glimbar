using System.Linq;
using System.Xml.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Tests;

public sealed class SettingsPageIndexTests
{
	[Theory]
	[InlineData("SettingsPagePowerAndBattery", "powersleep")]
	[InlineData("SettingsPageAudio", "sound")]
	[InlineData("SettingsPageTimeRegionLanguage", "regionlanguage")]
	[InlineData("SettingsPageTimeRegionKeyboard", "keyboard")]
	[InlineData("SettingsPageTimeRegionSpelling", "typing")]
	[InlineData("SettingsPageStorageSenseStorageOverview", "storagesense")]
	[InlineData("SettingsPageOtherUsers", "otherusers")]
	[InlineData("SettingsPageRationalizedSearchSettings", "search")]
	public void SelectPageLink_PrefersTheAdvertisedPolicyRegardlessOfCase(string pageId, string preferredPolicy)
	{
		string policies = $" fallback ; {preferredPolicy.ToUpperInvariant()} ;";

		Assert.Equal($"ms-settings:{preferredPolicy}", SettingsPageIndex.GetPageLink(pageId.ToLowerInvariant(), policies));
	}

	[Theory]
	[InlineData(null, null)]
	[InlineData(" ; ; ", null)]
	[InlineData(" ; audio ; surround-sound ", "ms-settings:audio")]
	public void SelectPageLink_UsesTheFirstNonEmptyPolicyWhenThePreferredOneIsMissing(string? policies, string? expected)
	{
		Assert.Equal(expected, SettingsPageIndex.GetPageLink("SettingsPageAudio", policies));
	}

	[Fact]
	public void BuildFromXml_UsesLaterLinkDefinitionsAndMergesLocalizedKeywordsInSourceOrder()
	{
		var labels = XDocument.Parse("""
			<Settings>
			  <SearchableContent>
			    <SettingIdentity><SettingPaths><Path>
			      <Node Type="Category">Media</Node><Node Type="Page"> SettingsPageAudio </Node>
			    </Path></SettingPaths></SettingIdentity>
			    <SettingInformation>
			      <Description>@audio</Description><HighKeywords>@priority</HighKeywords><Keywords>volume; Mixer</Keywords>
			    </SettingInformation>
			  </SearchableContent>
			  <SearchableContent>
			    <SettingIdentity><SettingPaths><Path>
			      <PageID> Display </PageID><Node Type="Page">SettingsPageAudio</Node><PolicyIds> display ; other </PolicyIds>
			    </Path></SettingPaths></SettingIdentity>
			    <SettingInformation><Description>Screen</Description></SettingInformation>
			  </SearchableContent>
			</Settings>
			""");
		var policies = XDocument.Parse("""
			<Settings>
			  <SearchableContent>
			    <SettingIdentity><SettingPaths><Path>
			      <PageID>settingspageaudio</PageID><PolicyIds>system; SOUND</PolicyIds>
			    </Path></SettingPaths></SettingIdentity>
			    <SettingInformation><Description>Audio</Description><Keywords>mixer; Input</Keywords></SettingInformation>
			  </SearchableContent>
			  <SearchableContent>
			    <SettingIdentity><SettingPaths><Path>
			      <PageID>SettingsPageAudio</PageID><PolicyIds>replacement</PolicyIds>
			    </Path></SettingPaths></SettingIdentity>
			    <SettingInformation><Description>Audio</Description><Keywords>@missing</Keywords></SettingInformation>
			  </SearchableContent>
			</Settings>
			""");

		var pages = SettingsPageIndex.BuildFromXml([labels, policies], resource => resource switch
		{
			"@audio" => " Audio ",
			"@priority" => " Output ; ; Volume ",
			"@missing" => null,
			_ => throw new Xunit.Sdk.XunitException($"Unexpected resource lookup: {resource}")
		});

		Assert.Collection(pages,
			audio =>
			{
				Assert.Equal("Audio", audio.Name);
				Assert.Equal("ms-settings:sound", audio.Link);
				Assert.Equal(new[] { "Output", "Volume", "Mixer", "Input" }, audio.Keywords);
			},
			display =>
			{
				Assert.Equal("Screen", display.Name);
				Assert.Equal("ms-settings:display", display.Link);
				Assert.Empty(display.Keywords);
			});
	}

	[Fact]
	public void BuildFromXml_DropsIncompleteEntriesAndKeepsDistinctNameAndLinkPairs()
	{
		static XElement Entry(string id, string policy, string name) =>
			new("SearchableContent",
				new XElement("SettingIdentity", new XElement("SettingPaths", new XElement("Path",
					new XElement("PageID", id), new XElement("PolicyIds", policy)))),
				new XElement("SettingInformation", new XElement("Description", name)));

		var document = new XDocument(new XElement("Settings",
			new XElement("SearchableContent"),
			Entry(" ", "unused", "Blank ID"),
			Entry("NoLink", " ; ", "Missing link"),
			Entry("Audio", "sound", "@missing"),
			Entry("Audio", "sound", "  "),
			Entry("Audio", "sound", "Devices"),
			Entry("Audio", "sound", "Speakers"),
			Entry("Bluetooth", "bluetooth", "Devices")));

		var pages = SettingsPageIndex.CreateIndex([new XDocument(), document], _ => null);

		Assert.Equal(new[] { ("Devices", "ms-settings:sound"), ("Speakers", "ms-settings:sound"), ("Devices", "ms-settings:bluetooth") },
			pages.Select(page => (page.Name, page.Link)));
	}

	[Fact]
	public void Search_RanksNameAndKeywordMatchesBeforeSubstringsAndOmitsUnrelatedPages()
	{
		SettingsPage[] pages =
		[
			Page("SurroundSound"), Page("Devices", "Sound card"), Page("Adjust sound"),
			Page("Music", "SOUND"), Page("Sound bar"), Page("Sound settings"), Page("Privacy")
		];

		var matches = SettingsPageIndex.Search(pages, "  Sound  ", 10);

		Assert.Equal(new[] { "Sound settings", "Sound bar", "Music", "Adjust sound", "Devices", "SurroundSound" },
			matches.Select(page => page.Name));
	}

	[Fact]
	public void Search_NormalizesPunctuationForExactAndPrefixMatches()
	{
		SettingsPage[] pages = [Page("Wi-Fi details"), Page("Wi-Fi settings"), Page("WiFi on"), Page("Wi Fi")];

		var matches = SettingsPageIndex.Search(pages, "wifi");

		Assert.Equal(new[] { "Wi Fi", "Wi-Fi settings", "WiFi on", "Wi-Fi details" }, matches.Select(page => page.Name));
	}

	[Fact]
	public void Search_BreaksTokenTiesByFirstTermKeywordHitsThenNameLengthAndAlphabeticalOrder()
	{
		SettingsPage[] pages =
		[
			Page("Power", "battery"), Page("Logs", "power battery"), Page("Apps", "power bank"),
			Page("TV", "power bank", "battery"), Page("Battery limits", "power policy"),
			Page("Battery power"), Page("Other", "power plans")
		];

		var matches = SettingsPageIndex.Search(pages, "po ba", 10);

		Assert.Equal(new[] { "Battery power", "Battery limits", "TV", "Apps", "Logs", "Power" },
			matches.Select(page => page.Name));
	}

	[Fact]
	public void Search_ChecksTrimmedQueryLengthAndLimitsResultsAfterSorting()
	{
		SettingsPage[] pages = [Page("Ab6"), Page("Ab5"), Page("Ab4"), Page("Ab3"), Page("Ab2"), Page("Ab1")];

		Assert.Empty(SettingsPageIndex.Search(pages, " a "));
		Assert.Empty(SettingsPageIndex.Search(pages, "ab", 0));
		Assert.Equal(new[] { "Ab1", "Ab2", "Ab3", "Ab4", "Ab5" },
			SettingsPageIndex.FindPages(pages, "ab").Select(page => page.Name));
		Assert.Same(pages[^1], Assert.Single(SettingsPageIndex.Search(pages, "ab", 1)));
	}

	private static SettingsPage Page(string name, params string[] keywords) => new(name, "ms-settings:test", keywords);
}
