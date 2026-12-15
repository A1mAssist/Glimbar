using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glimbar.App;
using Glimbar.Platform.Windows;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class SensorPrivacySettings
	{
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
				var chip = CreateCloseButton(PackageDisplayNameResolver.GetDisplayName(ignoredApp), () =>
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
			ContextMenu contextMenu = new ContextMenu
			{
				PlacementTarget = AddAppButton,
				Placement = PlacementMode.Bottom
			};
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
			if (recentApps.Length == 0)
			{
				contextMenu.Items.Add(new MenuItem
				{
					Header = GlimbarLocalization.Translate("No app has used the microphone, camera or screen capture lately."),
					IsEnabled = false
				});
			}
			foreach (var (appId, displayName) in recentApps)
			{
				string friendlyName = SensorActivityReader.GetFriendlyName(appId);
				var menuItem = new MenuItem
				{
					Header = string.Equals(displayName, friendlyName, StringComparison.CurrentCultureIgnoreCase)
						? displayName : $"{displayName}  ({friendlyName})"
				};
				menuItem.Click += (_, _) => SetIgnoredApps(Array.AsReadOnly<string>([.. IgnoredApps, appId]));
				contextMenu.Items.Add(menuItem);
			}
			contextMenu.IsOpen = true;
		}

		internal bool IsProcessAvailable(string processName)
		{
			return !SensorActivityReader.ContainsProcess(IgnoredApps, processName);
		}
	}
}
