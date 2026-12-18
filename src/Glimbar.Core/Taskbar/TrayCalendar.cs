using System;
using System.Globalization;

namespace Glimbar.Core.Taskbar;
public static class TrayCalendar
{
	public static DateTime FirstCell(DateTime day)
	{
		var first = day.Date.AddDays(1 - day.Day);
		return first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
	}

	private static readonly System.Globalization.ChineseLunisolarCalendar Lunar = new();
	public static string LunarText(DateTime date, bool full = false)
	{
		if (date < Lunar.MinSupportedDateTime || date > Lunar.MaxSupportedDateTime)
			return "";
		int y = Lunar.GetYear(date), m = Lunar.GetMonth(date), d = Lunar.GetDayOfMonth(date), leap = Lunar.GetLeapMonth(y);
		bool extra = m == leap;
		if (leap > 0 && m >= leap)
			m--;
		string month = (extra ? "闰" : "") + "正二三四五六七八九十冬腊"[m - 1] + "月";
		string day = d switch
		{
			10 => "初十",
			20 => "二十",
			30 => "三十",
			_ => "初十廿"[d / 10].ToString() + "一二三四五六七八九十"[(d - 1) % 10]
		};
		if (full)
			return "农历" + month + day;
		if (!extra)
		{
			string festival = (m, d) switch
			{
				(1, 1) => "春节",
				(1, 15) => "元宵",
				(5, 5) => "端午",
				(7, 7) => "七夕",
				(8, 15) => "中秋",
				(9, 9) => "重阳",
				(12, 8) => "腊八",
				_ => ""
			};
			if (festival != "")
				return festival;
		}

		if (m == 12 && date.AddDays(1) <= Lunar.MaxSupportedDateTime && Lunar.GetYear(date.AddDays(1)) != y)
			return "除夕";
		return d == 1 ? month : day;
	}
}
