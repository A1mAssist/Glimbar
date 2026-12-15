using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Widgets;

namespace Glimbar.Core.Formatting;

public static class DatePartFormatter
{
	public record struct CalendarParts(string Weekday, string Day, string Month, string Year, string Time, string Half);

	public record struct DayClockParts(string Day, string Date, string Time);

	public const int MinTileSize = 50;

	public const int MaxTileSize = 300;

	public const int DefaultTileSize = 100;

	public const int SizeStep = 10;

	public const string White = "white";

	public const string Black = "black";

	public const string Accent = "accent";

	public static readonly IReadOnlyList<(string Key, string Name, string? Hex)> ColorPresets = Array.AsReadOnly<(string, string, string?)>(new (string, string, string?)[12]
	{
		("white", "White", "#FFFFFF"),
		("black", "Black", "#000000"),
		("grey", "Grey", "#8E8E93"),
		("accent", "Accent", null),
		("red", "Red", "#FF453A"),
		("orange", "Orange", "#FF9F0A"),
		("yellow", "Yellow", "#FFD60A"),
		("green", "Green", "#30D158"),
		("teal", "Teal", "#64D2FF"),
		("blue", "Blue", "#0A84FF"),
		("purple", "Purple", "#BF5AF2"),
		("pink", "Pink", "#FF375F")
	});

	private static readonly CultureInfo s_culture = CultureInfo.GetCultureInfo("en-US");

	public const string ClassicStyle = "classic";

	public static readonly IReadOnlyList<(string Key, string Name)> StylePresets = Array.AsReadOnly<(string, string)>(new (string, string)[5]
	{
		("classic", "Classic"),
		("bigdate", "Big date"),
		("stacked", "Stacked words"),
		("outline", "Outline"),
		("mono", "Mono time")
	});

	public static string NormalizeStyle(string? key) =>
		key != null && StylePresets.Any(style => style.Key == key) ? key : ClassicStyle;

	// These two designs use English lettering, with the user's 12/24-hour preference.
	private static TimeFormatMode ResolveMode(TimeFormatMode mode, CultureInfo culture) =>
		TimeFormatSetting.Uses24HourClock(mode, culture) ? TimeFormatMode.Hour24 : TimeFormatMode.Hour12;

	public static CalendarParts FormatCalendar(DateTimeOffset value, TimeFormatMode mode, CultureInfo culture)
	{
		var (time, suffix) = TimeFormatSetting.SplitTime(value, ResolveMode(mode, culture), s_culture);
		return new(value.ToString("dddd", s_culture), value.ToString("dd", s_culture),
			value.ToString("MMMM", s_culture), value.ToString("yyyy", s_culture), time, suffix);
	}

	public static DayClockParts FormatDayClock(DateTimeOffset value, TimeFormatMode mode, CultureInfo culture)
	{
		string time = TimeFormatSetting.FormatTime(value, ResolveMode(mode, culture), s_culture).ToUpperInvariant();
		return new(value.ToString("dddd", s_culture).ToUpperInvariant(),
			value.ToString("dd  MMMM,  yyyy.", s_culture).ToUpperInvariant(), $"- {time} -");
	}

	public static int ClampSize(int size) => Math.Clamp(size, MinTileSize, MaxTileSize);

	public static int AdjustSize(int size, int steps) =>
		ClampSize(((int)Math.Round((double)ClampSize(size) / SizeStep) + steps) * SizeStep);

	public static string NormalizeColor(string? key)
	{
		string color = key?.Trim().ToLowerInvariant() ?? "";
		if (ColorPresets.Any(preset => preset.Key == color)) return color;
		return HexColorRegex.GetRegex().IsMatch(color) ? "#" + color.TrimStart('#').ToUpperInvariant() : White;
	}

	public static string? ResolveHexColor(string? key)
	{
		string color = NormalizeColor(key);
		return color.StartsWith('#') ? color : ColorPresets.First(preset => preset.Key == color).Hex;
	}
}
