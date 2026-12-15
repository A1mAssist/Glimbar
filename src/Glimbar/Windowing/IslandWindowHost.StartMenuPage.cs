using System;
using System.Collections.Generic;
using System.Windows;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class StartMenuPage
	{
		public required Action SuspendLauncherDismissal;

		public required AppSettings Settings;

		public required Action ReactivateLauncher;

		public required StartActions Actions;

		public required Action HideLauncherWithoutRestoringFocus;

		internal void ShowCommandMenu(IReadOnlyList<TrayMenuItem> items, Action<int> onSelected)
		{
			SuspendLauncherDismissal();
			IslandWindowHost.ShowTrayMenu(Settings, items, onSelected, ReactivateLauncher, ((int Left, int Top, int Right, int Bottom)?)null);
		}

		internal void OpenFileExplorer()
		{
			Actions.Launch("explorer.exe");
			HideLauncherWithoutRestoringFocus();
		}

		internal void OpenWindowsSettings()
		{
			Actions.Launch("ms-settings:");
			HideLauncherWithoutRestoringFocus();
		}

		internal void ShowPowerMenu()
		{
			ShowCommandMenu(Array.AsReadOnly<TrayMenuItem>(new TrayMenuItem[6]
			{
					new TrayMenuItem(1, GlimbarLocalization.Translate("Lock")),
					new TrayMenuItem(2, GlimbarLocalization.Translate("Sign out")),
					TrayMenuItem.Separator,
					new TrayMenuItem(3, GlimbarLocalization.Translate("Sleep")),
					new TrayMenuItem(4, GlimbarLocalization.Translate("Restart")),
					new TrayMenuItem(5, GlimbarLocalization.Translate("Shut down"))
			}), (int selectedIndex) =>
			{
				HideLauncherWithoutRestoringFocus();
				Actions.Power((StartPower)(selectedIndex - 1));
			});
		}

		internal void OnAccountClick(object sender, RoutedEventArgs e)
		{
			ShowCommandMenu(Array.AsReadOnly<TrayMenuItem>(new TrayMenuItem[4]
			{
					new TrayMenuItem(100, GlimbarLocalization.Translate("Change account settings")),
					TrayMenuItem.Separator,
					new TrayMenuItem(1, GlimbarLocalization.Translate("Lock")),
					new TrayMenuItem(2, GlimbarLocalization.Translate("Sign out"))
			}), (int commandId) =>
			{
				HideLauncherWithoutRestoringFocus();
				if (commandId == 100)
				{
					Actions.Launch("ms-settings:yourinfo");
				}
				else
				{
					Actions.Power((StartPower)(commandId - 1));
				}
			});
		}
	}
}
