using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed class AppLauncherCatalog
{
	internal static readonly TimeSpan AppsRefreshInterval = TimeSpan.FromSeconds(15);
	internal static readonly TimeSpan ShortcutsRefreshInterval = TimeSpan.FromSeconds(15);
	internal static readonly TimeSpan RecentFilesRefreshInterval = TimeSpan.FromSeconds(10);
	internal static readonly TimeSpan SettingsPagesRefreshInterval = TimeSpan.FromMinutes(10);

	internal IReadOnlyList<InstalledApp>? Apps;
	internal IReadOnlyList<StartFolderShortcut> Shortcuts = [];
	internal volatile Task InventoryReady = Task.CompletedTask;
	internal IReadOnlyList<RecentFile> RecentFiles = Array.Empty<RecentFile>();
	internal IReadOnlyList<SettingsPage>? SettingsPages;
	internal long AppsRefreshedAt;
	internal long ShortcutsRefreshedAt;
	internal long RecentFilesRefreshedAt;
	internal long SettingsPagesRefreshedAt;
	internal int AppsRefreshInFlight;
	internal int ShortcutsRefreshInFlight;
	internal int RecentFilesRefreshInFlight;
	internal int SettingsPagesRefreshInFlight;

	/// <summary>
	/// Reads Windows' installed apps and Start folders once at startup so the first
	/// Start open shows the full list instead of a loading state.
	/// </summary>
	public void WarmUp(IAppLauncherServices services, Func<object?> warmFolderIcon)
	{
		var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		InventoryReady = ready.Task;
		Thread thread = new(() =>
		{
			try
			{
				IReadOnlyList<InstalledApp> apps = InstalledAppCatalog.GetInstalledApps();
				if (apps.Count > 0)
				{
					Apps = apps;
					services.SetInstalledApps(apps);
					Volatile.Write(ref AppsRefreshedAt, Environment.TickCount64);
				}
				Shortcuts = RecentShortcutScanner.ScanStartMenuShortcuts();
				Volatile.Write(ref ShortcutsRefreshedAt, Environment.TickCount64);
				ready.SetResult();
				warmFolderIcon();
				services.PrewarmInstalledAppIcons(apps);
			}
			catch (Exception exception)
			{
				ready.TrySetResult();
				AppLogger.Log("Start: the app catalog warm-up failed: " + exception.Message);
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar start catalog warm-up"
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}
}
