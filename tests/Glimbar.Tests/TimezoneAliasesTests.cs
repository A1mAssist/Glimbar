using Glimbar.Core.Formatting;

namespace Glimbar.Tests;

public sealed class TimezoneAliasesTests
{
	[Theory]
	[InlineData("Asia/CALCUTTA", "Kolkata")]
	[InlineData("Asia/Saigon", "Ho Chi Minh City")]
	[InlineData("Asia/Katmandu", "Kathmandu")]
	[InlineData("Asia/Rangoon", "Yangon")]
	[InlineData("Europe/Kiev", "Kyiv")]
	[InlineData("Asia/Ulan_Bator", "Ulaanbaatar")]
	[InlineData("America/Godthab", "Nuuk")]
	[InlineData("Africa/Asmera", "Asmara")]
	[InlineData("Asia/Dacca", "Dhaka")]
	public void LegacyCityNamesResolveBeforeAppendingTheRegion(string zone, string city)
	{
		Assert.Equal(city, TimezoneAliases.GetCityLabel(zone, "  "));
		Assert.Equal($"{city}, Region", TimezoneAliases.GetCityLabel(zone, "  Region "));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("  ")]
	[InlineData("UTC")]
	[InlineData("Asia/__ ")]
	[InlineData("Europe/City1")]
	[InlineData("Area/City٢")]
	[InlineData("Etc/UTC")]
	[InlineData("SystemV/EST")]
	[InlineData("US/Eastern")]
	[InlineData("Canada/Pacific")]
	[InlineData("Mexico/General")]
	[InlineData("Brazil/East")]
	[InlineData("Chile/Continental")]
	public void InvalidOrNonCityIdentifiersDoNotProduceLocations(string? zone) =>
		Assert.Null(TimezoneAliases.GetCityLabel(zone, "Region"));

	[Fact]
	public void PrefixesAreCaseSensitiveAndOnlyTheLastComponentIsNormalized()
	{
		Assert.Equal("UTC", TimezoneAliases.GetCityLabel("etc/UTC", null));
		Assert.Equal("Buenos Aires", TimezoneAliases.GetCityLabel("America/Argentina/Buenos_Aires", ""));
		Assert.Equal("New  Delhi", TimezoneAliases.GetCityLabel("/_New__Delhi_", ""));
		Assert.Equal("City", TimezoneAliases.GetCityLabel("Area2//City", ""));
	}
}
