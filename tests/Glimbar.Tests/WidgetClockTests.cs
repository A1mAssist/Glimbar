using System.Globalization;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Tests;

public sealed class WidgetClockTests
{
	private static readonly DateTimeOffset Midnight = new(2026, 12, 14, 0, 5, 0, TimeSpan.Zero);

	[Theory]
	[InlineData(0, "12:05", "AM")]
	[InlineData(12, "12:05", "PM")]
	[InlineData(22, "10:05", "PM")]
	public void TwelveHourClockSuppliesMissingDesignators(int hour, string digits, string suffix)
	{
		var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
		culture.DateTimeFormat.ShortTimePattern = "HH:mm";
		culture.DateTimeFormat.AMDesignator = culture.DateTimeFormat.PMDesignator = "";
		Assert.Equal((digits, suffix), TimeFormatSetting.SplitTime(Midnight.AddHours(hour), TimeFormatMode.Hour12, culture));
	}

	[Fact]
	public void RelativeTimeShowsWeekdayOnlyWhenDateChanges()
	{
		var culture = CultureInfo.InvariantCulture;
		Assert.Equal("00:05", TimeFormatSetting.FormatRelativeTime(Midnight, Midnight, TimeFormatMode.Hour24, culture));
		Assert.Equal("Mon 00:05", TimeFormatSetting.FormatRelativeTime(Midnight, Midnight.AddMinutes(-10), TimeFormatMode.Hour24, culture));
		var clock = DatePartFormatter.FormatDayClock(Midnight, TimeFormatMode.Hour24, culture);
		Assert.Equal("14  DECEMBER,  2026.", clock.Date);
		Assert.Equal("- 00:05 -", clock.Time);
	}

	[Fact]
	public void StandaloneWidgetsAndStandardTilesHaveDifferentLimits()
	{
		Assert.Equal(180, WidgetSizeRules.ResolveSize(WidgetTiles.DayClock, null, 180));
		Assert.Equal(100, WidgetSizeRules.ResolveSize(WidgetTiles.AnalogClock, null, 180));
		Assert.Equal(300, WidgetSizeRules.ScaleSizeByDelta(WidgetTiles.Text, 100, 50, 50, 200, 200));
		Assert.Equal(220, WidgetSizeRules.ScaleSizeByDelta(WidgetTiles.Stats, 100, 50, 50, 200, 200));
		Assert.Equal(60, WidgetSizeRules.ScaleSizeByDelta(WidgetTiles.Stats, 100, 50, 50, -50, -50));
		Assert.Equal(120, WidgetSizeRules.ScaleSizeByDelta(WidgetTiles.Stats, 120, 0, 50, -50, -50));
		Assert.True(WidgetSizeRules.IsNearCorner(90, 82, 100, 100));
		Assert.False(WidgetSizeRules.IsNearCorner(90, 81, 100, 100));
	}

	[Fact]
	public void AnimatedWidgetsSlowDownWhenIdle()
	{
		Assert.Equal(1.0 / 15, IslandController.GetWidgetRefreshSeconds(WidgetTiles.MusicRecord, false, true));
		Assert.Equal(20, IslandController.GetWidgetRefreshSeconds(WidgetTiles.MusicRecord, false));
		Assert.Equal(1, IslandController.GetWidgetRefreshSeconds(WidgetTiles.Timer, true));
		Assert.Equal(20, IslandController.GetWidgetRefreshSeconds(WidgetTiles.Timer, false));
		Assert.Equal(300, IslandController.GetWidgetRefreshSeconds(WidgetTiles.Currency, true));
	}
}
