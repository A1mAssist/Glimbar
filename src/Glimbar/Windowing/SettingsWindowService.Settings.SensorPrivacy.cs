using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private FrameworkElement BuildSensorPrivacyPage(AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings, SettingsContext context)
	{
		var privacy = new SensorPrivacySettings
		{
			Owner = this,
			UpdateSettings = updateSettings,
			Context = context,
			IgnoredApps = settings.PrivacyIgnoredApps,
			IgnoredAppsPanel = new WrapPanel
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
			},
			AddAppButton = CreateTextButton("Add app"),
			IgnoredAppsDescription = CreateTextBlock("", _secondaryTextBrush, 11.5)
		};
		privacy.AddAppButton.Margin = new Thickness(0.0, 3.0, 0.0, 3.0);
		privacy.IgnoredAppsDescription.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		privacy.AddAppButton.Click += privacy.OnAddIgnoredAppClick;
		privacy.RebuildIgnoredApps();
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 14.0)
		};
		stackPanel.Children.Add(CreateTextBlock(Labels.IgnoreTheseApps.Title, _primaryTextBrush, 14.0, FontWeights.SemiBold));
		TextBlock textBlock = CreateTextBlock(Labels.IgnoreTheseApps.Description, _secondaryTextBrush, 12.0);
		textBlock.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		stackPanel.Children.Add(textBlock);
		stackPanel.Children.Add(privacy.IgnoredAppsPanel);
		stackPanel.Children.Add(privacy.IgnoredAppsDescription);
		RegisterSearchableSettingRow(Labels.IgnoreTheseApps, stackPanel);
		return stackPanel;
	}
}
