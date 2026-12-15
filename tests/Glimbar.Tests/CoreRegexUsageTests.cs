using System;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets;

namespace Glimbar.Tests;

public sealed class CoreRegexUsageTests
{
	[Theory]
	[InlineData("#abc", ClipType.Colour)]
	[InlineData("rgba(12, 34, 56)", ClipType.Colour)]
	[InlineData("C:\\Users\\Ada\\notes.txt", ClipType.Path)]
	[InlineData("ordinary text", ClipType.Text)]
	public void ClipboardClassification_PreservesStaticRegexCases(string input, ClipType expectedType)
	{
		Assert.Equal(expectedType, ClipboardContentMatch.ClassifyText(input).Type);
	}

	[Theory]
	[InlineData("USB Microphone (Realtek)", "Realtek", true)]
	[InlineData("Studio mic", null, true)]
	[InlineData("Studio mixer", null, false)]
	public void MicrophoneDetection_PreservesTokenBoundaries(string friendlyName, string? deviceName, bool expected)
	{
		Assert.Equal(expected, MicrophoneDetector.IsMicrophone(friendlyName, deviceName));
	}

	[Fact]
	public void AppNameTokenization_PreservesUnicodeWordSplitting()
	{
		Assert.Equal(new[] { "Glimbar", "Desktop", "工具" }, AppNameMatcher.Tokenize("Glimbar-Desktop 工具").ToArray());
	}

	[Fact]
	public void TimeFormatDetection_IgnoresQuotedLiteralsAndTimeMarkers()
	{
		CultureInfo culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
		culture.DateTimeFormat.ShortTimePattern = "'H' h:mm tt";

		Assert.False(TimeFormatSetting.Uses24HourClock(TimeFormatMode.System, culture));

		var formatted = TimeFormatSetting.SplitTime(
			new DateTimeOffset(2026, 12, 13, 9, 5, 0, TimeSpan.Zero),
			TimeFormatMode.System,
			culture);

		Assert.Equal("H 9:05", formatted.Digits);
		Assert.Equal("AM", formatted.Suffix);
	}
}
