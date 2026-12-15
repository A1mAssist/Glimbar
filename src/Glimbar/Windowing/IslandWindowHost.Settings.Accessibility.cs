using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void BuildAccessibilitySettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings, Action onChanged)
	{
		List<(string, string)> options = new List<(string, string)>
		{
			("auto", GlimbarLocalization.Translate("Same as Windows")),
			("on", GlimbarLocalization.Translate("On")),
			("off", GlimbarLocalization.Translate("Off"))
		};
		panel.Children.Add(CreateSectionHeading("Reading"));
		List<(string Key, string Label)> sizes = new()
		{
			("0", GlimbarLocalization.Translate("Same as Windows")),
			("1", GlimbarLocalization.Translate("Default")),
			("1.15", GlimbarLocalization.Translate("Large")),
			("1.3", GlimbarLocalization.Translate("Larger")),
			("1.5", GlimbarLocalization.Translate("Largest")),
			("1.75", GlimbarLocalization.Translate("Extra large"))
		};
		string selectedSize = settings.WindowTextSize <= 0 ? "0" : sizes.Skip(1)
			.Select(size => size.Key)
			.OrderBy(key => Math.Abs(double.Parse(key, CultureInfo.InvariantCulture) - settings.WindowTextSize))
			.First();
		panel.Children.Add(BuildSettingsSection(BuildComboBoxRow(Labels.TextSize, sizes, selectedSize, key =>
		{
			updateSettings(current => current with { WindowTextSize = double.Parse(key, CultureInfo.InvariantCulture) });
			onChanged();
		}), BuildComboBoxRow(Labels.HigherContrastText, options, FormatAccessibilityOption(settings.HigherContrast), key =>
		{
			updateSettings(current => current with { HigherContrast = ParseAccessibilityOption(key) });
			onChanged();
		})));
		panel.Children.Add(CreateSectionHeading("Motion and timing"));
		panel.Children.Add(BuildSettingsSection(BuildComboBoxRow(Labels.ReduceMotion, options, FormatAccessibilityOption(settings.ReduceMotion), key =>
		{
			updateSettings(current => current with { ReduceMotion = ParseAccessibilityOption(key) });
		}), BuildToggleRow(Labels.KeepNoticesLonger, settings.LongerNotices, (bool longerNotices) =>
		{
			updateSettings(current => current with { LongerNotices = longerNotices });
			return longerNotices;
		})));
		TextBlock textBlock = CreateTextBlock("To make the island and its text bigger, use Size under Appearance.", _secondaryTextBrush, 11.5);
		textBlock.TextWrapping = TextWrapping.Wrap;
		textBlock.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		panel.Children.Add(textBlock);
		TextBlock shortcutHint = CreateTextBlock("Everything the island does also has a keyboard shortcut. See and change them under Keys.", _secondaryTextBrush, 11.5);
		shortcutHint.TextWrapping = TextWrapping.Wrap;
		shortcutHint.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		panel.Children.Add(shortcutHint);
	}

	internal static string FormatAccessibilityOption(bool? value) => value switch
	{
		true => "on",
		false => "off",
		null => "auto"
	};

	internal static bool? ParseAccessibilityOption(string option) => option switch
	{
		"on" => true,
		"off" => false,
		_ => null
	};
}
