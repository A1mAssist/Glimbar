using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class SensorPrivacySettings
	{
		internal required SettingsWindowService Owner;

		public required IReadOnlyList<string> IgnoredApps;

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		public required WrapPanel IgnoredAppsPanel;

		public required Button AddAppButton;

		public required TextBlock IgnoredAppsDescription;

		public required SettingsContext Context;

		internal void SetIgnoredApps(IReadOnlyList<string> ignoredApps)
		{
			IgnoredApps = ignoredApps;
			UpdateSettings(current => current with { PrivacyIgnoredApps = ignoredApps });
			RebuildIgnoredApps();
		}

		internal void RebuildIgnoredApps()
		{
			IgnoredAppsPanel.Children.Clear();
			foreach (string ignoredApp in IgnoredApps)
			{
				var chip = Owner.CreateCloseButton(PackageDisplayNameResolver.GetDisplayName(ignoredApp), () =>
				{
					string key = SensorActivityReader.NormalizeProcessName(ignoredApp);
					SetIgnoredApps(IgnoredApps.Where(app => SensorActivityReader.NormalizeProcessName(app) != key).ToArray());
				});
				chip.ToolTip ??= ignoredApp;
				IgnoredAppsPanel.Children.Add(chip);
			}
			IgnoredAppsPanel.Children.Add(AddAppButton);
			IgnoredAppsDescription.Text = ((IgnoredApps.Count == 0) ? GlimbarLocalization.Translate("Apps that keep the microphone open in the background can be added here, so only real use lights the dot.") : GlimbarLocalization.Translate("These apps never light the dot."));
		}

		internal void OnAddIgnoredAppClick(object sender, RoutedEventArgs e)
		{
			IReadOnlyList<string> source;
			try
			{
				source = Context.PrivacyApps?.Invoke() ?? Array.Empty<string>();
			}
			catch (Exception ex)
			{
				AppLogger.Log("Sensor apps for Settings: " + ex.Message);
				source = Array.Empty<string>();
			}
			var recentApps = source.Where(IsProcessAvailable)
				.Select(id => (Id: id, Name: PackageDisplayNameResolver.GetDisplayName(id)))
				.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
				.ToArray();
			var menuItems = new List<TrayMenuItem>();
			if (recentApps.Length == 0)
			{
				menuItems.Add(new TrayMenuItem(0, GlimbarLocalization.Translate("No app has used the microphone, camera or screen capture lately."), enabled: false));
			}
			foreach (var (appId, displayName) in recentApps)
			{
				string friendlyName = SensorActivityReader.GetFriendlyName(appId);
				menuItems.Add(new TrayMenuItem(menuItems.Count + 1,
					string.Equals(displayName, friendlyName, StringComparison.CurrentCultureIgnoreCase)
						? displayName : $"{displayName}  ({friendlyName})"));
			}
			Owner.ShowSettingsMenu(AddAppButton, menuItems, command =>
			{
				int index = command - 1;
				if (index >= 0 && index < recentApps.Length)
					SetIgnoredApps(Array.AsReadOnly<string>([.. IgnoredApps, recentApps[index].Id]));
			});
		}

		internal bool IsProcessAvailable(string processName)
		{
			return !SensorActivityReader.ContainsProcess(IgnoredApps, processName);
		}
	}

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
