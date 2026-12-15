using System;

namespace Glimbar.Core.Widgets.Data;

public static class WeatherStyleSetting
{
	public const string Minimal = "minimal";
	public const string Colourful = "colourful";

	private static volatile WeatherStyle _style;

	public static WeatherStyle Style { get => _style; set => _style = value; }

	public static WeatherStyle ParseStyle(string? style) =>
		string.Equals(style?.Trim(), Colourful, StringComparison.OrdinalIgnoreCase) ? WeatherStyle.Colourful : WeatherStyle.Minimal;

	public static string FormatStyle(WeatherStyle style) => style == WeatherStyle.Minimal ? Minimal : Colourful;
}
