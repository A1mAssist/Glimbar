using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Glimbar.Core.Widgets;

namespace Glimbar.Core.Formatting;

public static partial class TimeFormatSetting
{
	private const string TimeMarkerPattern = "\\s*t+\\s*";
	private const RegexOptions TimeMarkerOptions = RegexOptions.None;
	private const string QuotedLiteralPattern = "'[^']*'";
	private const RegexOptions QuotedLiteralOptions = RegexOptions.None;

	[GeneratedRegex(TimeMarkerPattern, TimeMarkerOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex TimeMarkerSourceGenerated();

	[GeneratedRegex(QuotedLiteralPattern, QuotedLiteralOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex QuotedLiteralSourceGenerated();

	private static readonly Regex TimeMarkerRegex = RegexDefaultMatchTimeout.Preserve(
		TimeMarkerPattern, TimeMarkerOptions, TimeMarkerSourceGenerated(), RegexDefaultMatchTimeout.Value);

	private static readonly Regex QuotedLiteralRegex = RegexDefaultMatchTimeout.Preserve(
		QuotedLiteralPattern, QuotedLiteralOptions, QuotedLiteralSourceGenerated(), RegexDefaultMatchTimeout.Value);

	public const string SystemDefault = "system";

	public const string Hour12 = "12h";

	public const string Hour24 = "24h";

	private static volatile TimeFormatMode s_timeFormatMode;

	private static readonly ConcurrentDictionary<string, bool> ClockFormatCache = new();
	private static readonly ConcurrentDictionary<string, string> DigitsPatternCache = new();

	public static TimeFormatMode TimeFormatMode { get => s_timeFormatMode; set => s_timeFormatMode = value; }

	public static TimeFormatMode ParseMode(string? key) => key?.Trim().ToLowerInvariant() switch
	{
		Hour12 => TimeFormatMode.Hour12,
		Hour24 => TimeFormatMode.Hour24,
		_ => TimeFormatMode.System
	};

	public static string GetSettingKey(TimeFormatMode mode) => mode switch
	{
		TimeFormatMode.Hour12 => Hour12,
		TimeFormatMode.Hour24 => Hour24,
		_ => SystemDefault
	};

	public static bool Uses24HourClock(TimeFormatMode mode, CultureInfo culture) => mode switch
	{
		TimeFormatMode.Hour24 => true,
		TimeFormatMode.Hour12 => false,
		_ => Is24HourPattern(culture.DateTimeFormat.ShortTimePattern)
	};

	public static string FormatTime(DateTimeOffset value) => FormatTime(value, TimeFormatMode, CultureInfo.CurrentCulture);

	public static string FormatTime(DateTimeOffset value, TimeFormatMode mode, CultureInfo culture)
	{
		string pattern = culture.DateTimeFormat.ShortTimePattern;
		bool use24Hour = Uses24HourClock(mode, culture);
		if (Is24HourPattern(pattern) == use24Hour) return value.ToString(pattern, culture);
		return use24Hour ? value.ToString("HH:mm", culture) : $"{Get12HourDigits(value)} {GetDesignator(value, culture)}";
	}

	public static (string Digits, string Suffix) SplitTime(DateTimeOffset value) => SplitTime(value, TimeFormatMode, CultureInfo.CurrentCulture);

	public static (string Digits, string Suffix) SplitTime(DateTimeOffset value, TimeFormatMode mode, CultureInfo culture)
	{
		if (Uses24HourClock(mode, culture)) return (FormatTime(value, mode, culture), "");
		string pattern = culture.DateTimeFormat.ShortTimePattern;
		string digitsPattern = Is24HourPattern(pattern) ? "" : DigitsPatternCache.GetOrAdd(pattern,
			static format => TimeMarkerRegex.Replace(format, "").Trim());
		string digits = digitsPattern.Length == 0 ? Get12HourDigits(value) : value.ToString(digitsPattern, culture);
		return (digits, GetDesignator(value, culture));
	}

	public static string FormatRelativeTime(DateTimeOffset value, DateTimeOffset today) =>
		FormatRelativeTime(value, today, TimeFormatMode, CultureInfo.CurrentCulture);

	public static string FormatRelativeTime(DateTimeOffset value, DateTimeOffset today, TimeFormatMode mode, CultureInfo culture)
	{
		string time = FormatTime(value, mode, culture);
		return value.Date == today.Date ? time : value.ToString("ddd", culture) + " " + time;
	}

	private static string Get12HourDigits(DateTimeOffset value) => $"{(value.Hour + 11) % 12 + 1}:{value.Minute:00}";

	private static string GetDesignator(DateTimeOffset value, CultureInfo culture)
	{
		var format = culture.DateTimeFormat;
		bool morning = value.Hour < 12;
		string suffix = morning ? format.AMDesignator : format.PMDesignator;
		return suffix.Length > 0 ? suffix : (morning ? "AM" : "PM");
	}

	private static bool Is24HourPattern(string pattern) => ClockFormatCache.GetOrAdd(pattern,
		static format => QuotedLiteralRegex.Replace(format, "").Contains('H'));
}
