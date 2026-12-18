using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class FormattingAndClipboardTests
{
	[Fact]
	public void CalendarAndDayClockFormattingMatchEnglishStyle()
	{
		DateTimeOffset value = new(2026, 12, 18, 15, 4, 0, TimeSpan.Zero);
		CultureInfo culture = CultureInfo.GetCultureInfo("en-US");

		DatePartFormatter.CalendarParts day = DatePartFormatter.FormatCalendar(value, TimeFormatMode.Hour24, culture);
		Assert.Equal("Friday", day.Weekday);
		Assert.Equal("18", day.Day);
		Assert.Equal("December", day.Month);
		Assert.Equal("2026", day.Year);
		Assert.Equal("15:04", day.Time);
		Assert.Equal("", day.Half);

		DatePartFormatter.CalendarParts afternoon = DatePartFormatter.FormatCalendar(value, TimeFormatMode.Hour12, culture);
		Assert.Equal("3:04", afternoon.Time);
		Assert.Equal("PM", afternoon.Half);

		DatePartFormatter.DayClockParts clock = DatePartFormatter.FormatDayClock(value, TimeFormatMode.Hour24, culture);
		Assert.Equal("FRIDAY", clock.Day);
		Assert.Equal("18  DECEMBER,  2026.", clock.Date);
		Assert.Equal("- 15:04 -", clock.Time);
	}

	[Fact]
	public void DatePartSizesAndColorsNormalizeSafely()
	{
		Assert.Equal(50, DatePartFormatter.ClampSize(-1));
		Assert.Equal(300, DatePartFormatter.ClampSize(999));
		Assert.Equal(110, DatePartFormatter.AdjustSize(100, 1));
		Assert.Equal(50, DatePartFormatter.AdjustSize(60, -5));
		Assert.Equal("classic", DatePartFormatter.NormalizeStyle("unknown"));
		Assert.Equal("mono", DatePartFormatter.NormalizeStyle("mono"));
		Assert.Equal("#A1B2C3", DatePartFormatter.NormalizeColor("a1b2c3"));
		Assert.Equal("white", DatePartFormatter.NormalizeColor("not-a-color"));
		Assert.Null(DatePartFormatter.ResolveHexColor("accent"));
		Assert.Equal("#FF453A", DatePartFormatter.ResolveHexColor("red"));
	}

	[Fact]
	public void UnitCalculatorHandlesPrecedencePercentageAndErrors()
	{
		CalcResult arithmetic = UnitExpressionCalculator.Evaluate("2 + 3 * 4");
		Assert.True(arithmetic.Ok);
		Assert.Equal(14, arithmetic.Value);
		Assert.Equal("14", arithmetic.Text);

		CalcResult percent = UnitExpressionCalculator.Evaluate("(50% + 25%) * 80");
		Assert.True(percent.Ok);
		Assert.Equal(60, percent.Value, 6);
		Assert.Equal("60", percent.Text);

		CalcResult divideByZero = UnitExpressionCalculator.Evaluate("1 / 0");
		Assert.False(divideByZero.Ok);
		Assert.Contains("divide by zero", divideByZero.Text, StringComparison.OrdinalIgnoreCase);
		Assert.False(UnitExpressionCalculator.Evaluate("2 +").Ok);
		Assert.False(UnitExpressionCalculator.Evaluate("").Ok);
		Assert.Equal("1,234,567", UnitExpressionCalculator.FormatNumber(1_234_567));
	}

	[Fact]
	public void UnitCalculatorConvertsUnitsAndCurrencies()
	{
		CalcResult distance = UnitExpressionCalculator.Evaluate("1 km to m");
		Assert.True(distance.Ok);
		Assert.Equal(1000, distance.Value, 4);
		Assert.Equal("1,000 m", distance.Text);

		CalcResult temperature = UnitExpressionCalculator.Evaluate("32 f to c");
		Assert.True(temperature.Ok);
		Assert.Equal(0, temperature.Value, 4);
		Assert.Equal("0 °C", temperature.Text);

		CalcResult currency = UnitExpressionCalculator.Evaluate("10 usd to cny", (from, to) => from == "USD" && to == "CNY" ? 7.2 : null);
		Assert.True(currency.Ok);
		Assert.Equal(72, currency.Value, 4);
		Assert.Equal("72.00 CNY", currency.Text);
		Assert.False(UnitExpressionCalculator.Evaluate("10 usd to cny").Ok);
	}

	[Fact]
	public void ClipboardFilterClassifiesEntriesAndImageAddresses()
	{
		Assert.True(ClipboardCaptureFilter.ShouldPreferImageOverText(""));
		Assert.True(ClipboardCaptureFilter.ShouldPreferImageOverText("https://example.test/image.PNG?size=large"));
		Assert.True(ClipboardCaptureFilter.ShouldPreferImageOverText("data:image/png;base64,abc"));
		Assert.False(ClipboardCaptureFilter.ShouldPreferImageOverText("report.pdf"));
		Assert.False(ClipboardCaptureFilter.ShouldPreferImageOverText("two words.png"));
		Assert.True(ClipboardCaptureFilter.IsImageFile("photo.avif"));
		Assert.False(ClipboardCaptureFilter.IsImageFile("photo.txt"));

		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.All, ClipType.Link, false, null, false));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Text, ClipType.Code, false, null, false));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Links, ClipType.Link, false, null, false));
		Assert.False(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Text, false, null, true));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Text, false, ["one.png", "two.jpg"], false));
		Assert.False(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Text, false, ["one.png", "note.txt"], false));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Files, ClipType.Path, false, null, false));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Pinned, ClipType.Text, false, null, true));
		Assert.Equal("hello world", ClipboardCaptureFilter.BuildSnippetLabel("\n  hello   world  \nsecond"));
		Assert.Equal("12345678901234567890123…", ClipboardCaptureFilter.BuildSnippetLabel("123456789012345678901234567890"));
	}
}
