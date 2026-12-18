using System;
using System.Globalization;
using Glimbar.Core.Taskbar;
using Xunit;

namespace Glimbar.Core.Tests;
public class TrayCalendarTests
{
	[Theory]
	[InlineData(2026, 2, 17, "春节")]
	[InlineData(2026, 9, 25, "中秋")]
	[InlineData(2026, 2, 16, "除夕")]
	[InlineData(2025, 7, 25, "闰六月")]
	[InlineData(2025, 8, 1, "初八")]
	[InlineData(1900, 1, 1, "")]
	public void LabelsChineseDates(int year, int month, int day, string label) => Assert.Equal(label, TrayCalendar.LunarText(new DateTime(year, month, day)));
	[Theory]
	[InlineData(2027, 1, 2026, 53)]
	[InlineData(2024, 12, 2024, 48)]
	[InlineData(2024, 1, 2024, 1)]
	public void MondayGridUsesIsoWeekYear(int year, int month, int weekYear, int week)
	{
		var first = TrayCalendar.FirstCell(new DateTime(year, month, 15));
		Assert.Equal(DayOfWeek.Monday, first.DayOfWeek);
		Assert.Equal(weekYear, ISOWeek.GetYear(first));
		Assert.Equal(week, ISOWeek.GetWeekOfYear(first));
		Assert.InRange((new DateTime(year, month, 1) - first).Days, 0, 6);
	}

	[Theory]
	[InlineData(-100, 352, -1920, 0, -352)]
	[InlineData(20, 352, 0, 1920, 0)]
	[InlineData(900, 352, 0, 1920, 724)]
	public void BoundsStayOnSourceDisplay(int center, int width, int left, int right, int expected) => Assert.Equal(expected, TrayCardPolicy.Left(center, width, left, right));
	[Fact]
	public void BadgeHighlightsOnlyNewNotificationsUntilOpened()
	{
		Assert.False(TrayCardPolicy.Highlight(4, false, false, 10, 0, false));
		Assert.True(TrayCardPolicy.Highlight(5, true, false, 11, 10, false));
		Assert.True(TrayCardPolicy.Highlight(4, true, true, 11, 11, false));
		Assert.False(TrayCardPolicy.Highlight(4, true, true, 11, 11, true));
		Assert.False(TrayCardPolicy.Highlight(0, true, true, 0, 11, false));
	}
}
