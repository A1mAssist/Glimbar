using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private bool _appsLoaded;

		private bool _shortcutsLoaded;

		private static IReadOnlyList<InstalledApp>? _startAppCatalog;

		private static IReadOnlyList<StartFolderShortcut> _startFolderShortcuts = [];

		/// <summary>
		/// Reads Windows' installed apps and Start folders once at startup so the first
		/// Start open shows the full list instead of a loading state.
		/// </summary>
		internal static void WarmUpCatalog()
		{
			Thread thread = new(() =>
			{
				try
				{
					IReadOnlyList<InstalledApp> apps = InstalledAppCatalog.GetInstalledApps();
					if (apps.Count > 0)
					{
						_startAppCatalog = apps;
						_installedApps = apps;
					}
					_startFolderShortcuts = RecentShortcutScanner.ScanStartMenuShortcuts();
					IslandWindowHost.PrewarmInstalledAppIcons(apps);
				}
				catch (Exception exception)
				{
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

		private void ReloadCatalog()
		{
			_pinnedFolders = _settings.StartPins?.ToList() ?? [];
			_openedStartFolder = null;
			_apps = (_startAppCatalog ?? _installedApps ?? Array.Empty<InstalledApp>()).ToList();
			if (_folderShortcuts.Count == 0)
				_folderShortcuts = _startFolderShortcuts;
			_pressedRow = null;
			if (_searchBox.Text.Length > 0)
			{
				// Clearing a real search rebuilds Home via TextChanged. Whitespace never entered Search.
				bool wasSearching = _view == AppLauncherView.Search;
				_searchBox.Clear();
				if (wasSearching)
					return;
			}
			BuildHomeView();
		}

		private void StartCatalogWatchers()
		{
			IslandWindowHost.RunOnDedicatedThread(_window.Dispatcher, (Func<IReadOnlyList<InstalledApp>>)InstalledAppCatalog.GetInstalledApps, (Action<IReadOnlyList<InstalledApp>>)((IReadOnlyList<InstalledApp> installedApps) =>
			{
				if (installedApps.Count != 0)
				{
					_startAppCatalog = installedApps;
					var cachedApps = _installedApps;
					if (cachedApps is null || !cachedApps.SequenceEqual(installedApps) || !_apps.SequenceEqual(installedApps))
					{
						_installedApps = installedApps;
						_apps = installedApps.ToList();
						ResolveWindowsStartPinnedApps();
						LogCatalogSummary();
						RequestViewRefresh();
					}
					_appsLoaded = true;
				}
			}), "Start's apps", (Action?)null);
			IslandWindowHost.RunOnDedicatedThread(_window.Dispatcher, (Func<IReadOnlyList<StartFolderShortcut>>)RecentShortcutScanner.ScanStartMenuShortcuts, (Action<IReadOnlyList<StartFolderShortcut>>)((IReadOnlyList<StartFolderShortcut> folderShortcuts) =>
			{
				_startFolderShortcuts = folderShortcuts;
				if (!_folderShortcuts.SequenceEqual(folderShortcuts))
				{
					_folderShortcuts = folderShortcuts;
					ResolveWindowsStartPinnedApps();
					LogCatalogSummary();
					if (_view is AppLauncherView.Search or AppLauncherView.Home)
					{
						RequestViewRefresh();
					}
				}
				_shortcutsLoaded = true;
			}), "Start's folders", (Action?)null);
			RefreshWindowsStartPins(invalidateCache: false);
			IslandWindowHost.RunOnDedicatedThread(_window.Dispatcher, (Func<IReadOnlyList<RecentFile>>)(() => RecentFilesReader.GetRecentFiles(60)), (Action<IReadOnlyList<RecentFile>>)((IReadOnlyList<RecentFile> recentFiles) =>
			{
				if (!_recentFiles.SequenceEqual(recentFiles))
				{
					_recentFiles = recentFiles;
					if (_view is AppLauncherView.Home or AppLauncherView.Search)
					{
						RequestViewRefresh();
					}
				}
			}), "Start's recent files", (Action?)null);
			if (_settingsPages != null)
			{
				return;
			}
			IslandWindowHost.RunOnDedicatedThread(_window.Dispatcher, (Func<IReadOnlyList<SettingsPage>>)WindowsSettingsCatalog.LoadPages, (Action<IReadOnlyList<SettingsPage>>)((IReadOnlyList<SettingsPage> settingsPages) =>
			{
				_settingsPages = settingsPages;
				if (_view == AppLauncherView.Search)
				{
					BuildSearchResults();
				}
			}), "Start's settings", (Action?)null);
		}

		private void LogCatalogSummary()
		{
			if (_apps.Count != 0 && _folderShortcuts.Count != 0)
			{
				string text = $"Start: {_apps.Count} apps in Windows' list, {GetFilteredStartMenuApps().Count()} more only in Start's folders";
				if (text != _catalogSummary)
				{
					_catalogSummary = text;
					AppLogger.Log(text);
				}
			}
		}

		private void OnWindowsStartPinsRead(WindowsStartMenuPinSnapshot snapshot)
		{
			_readingWindowsStartPins = false;
			// Keep the last successful export on transient failures, including an intentionally empty layout.
			if (!ReferenceEquals(_windowsStartPins, snapshot) && (snapshot.IsAvailable || _windowsStartPins?.IsAvailable != true))
			{
				bool changed = _windowsStartPins?.IsAvailable != snapshot.IsAvailable || !_windowsStartPins.Pins.SequenceEqual(snapshot.Pins);
				_windowsStartPins = snapshot;
				if (changed)
				{
					ResolveWindowsStartPinnedApps();
					if (IsOpen && _view == AppLauncherView.Home)
						RequestViewRefresh();
				}
			}
			if (_windowsStartPinsRefreshPending)
			{
				_windowsStartPinsRefreshPending = false;
				RefreshWindowsStartPins(invalidateCache: true);
			}
		}

		private void RefreshWindowsStartPins(bool invalidateCache, int delayMilliseconds = 0)
		{
			if (_readingWindowsStartPins)
			{
				_windowsStartPinsRefreshPending = true;
				return;
			}
			_readingWindowsStartPins = true;
			RunOnDedicatedThread(_window.Dispatcher, () =>
			{
				if (delayMilliseconds > 0)
					Thread.Sleep(delayMilliseconds);
				if (invalidateCache)
					WindowsStartMenuLayoutReader.InvalidateCache();
				return WindowsStartMenuLayoutReader.ReadCurrent();
			}, OnWindowsStartPinsRead, "Windows Start's pinned apps", () => OnWindowsStartPinsRead(new(false, [])));
		}

		private void ResolveWindowsStartPinnedApps()
		{
			if (_windowsStartPins is { IsAvailable: true } layout)
			{
				_windowsStartPinnedApps = WindowsStartMenuLayoutReader.ResolvePinnedApps(layout.Pins, _apps, _folderShortcuts);
				if (_appsLoaded && _shortcutsLoaded)
					WindowsStartPinsStore.Keep(layout, _windowsStartPinnedApps);
			}
		}

		private void RequestViewRefresh()
		{
			if (_renderingHandler == null)
			{
				RefreshCurrentView();
			}
			else
			{
				_refreshPending = true;
			}
		}

		private void RefreshCurrentView()
		{
			int previousIndex = _rowIndex;
			_startMenuItems = WindowsStartMenuCatalog.Build(_apps, _folderShortcuts);
			TraceStep("redraw begins", false, false);
			switch (_view)
			{
				case AppLauncherView.Search:
					BuildSearchResults();
					break;
				case AppLauncherView.Folder:
					OpenFolderView(_folderIndex, false);
					break;
				default:
					BuildHomeView();
					break;
			}
			if (previousIndex >= 0 && previousIndex < _rows.Count && _view != AppLauncherView.Search)
			{
				SelectRow(previousIndex, false);
			}
		}

		private void LaunchApp(string target)
		{
			Actions.Launch(target);
			HideWithoutForegroundRestore();
		}

		private static bool IsSamePath(string left, string right)
		{
			return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
		}

		private IEnumerable<InstalledApp> GetFilteredStartMenuApps()
		{
			List<(string, string)> list = new List<(string, string)>();
			list.AddRange(_apps.Select((InstalledApp app) => (Name: app.Name, ShellPath: app.ShellPath)));
			return from shortcut in StartMenuShortcutFilter.SelectUnlistedShortcuts(list.AsReadOnly(), _folderShortcuts)
				   select new InstalledApp(shortcut.Name, shortcut.Path);
		}

		private bool IsValidShellTarget(string path)
		{
			return ShellTargetValidator.IsAllowedTarget(path, ResolveTargetTitle(path), _folderShortcuts, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
		}

		private string ResolveTargetTitle(string path)
		{
			string? name = _apps.FirstOrDefault(app => IsSamePath(app.ShellPath, path))?.Name
				?? _folderShortcuts.FirstOrDefault(shortcut => IsSamePath(shortcut.Path, path))?.Name;
			if (name is not null)
				return name;

			return TaskbarPinStore.GetPackagedDisplayName(path) ?? GetFileDescription(path);
		}

		private static string GetFileDescription(string path)
		{
			try
			{
				if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
				{
					string? fileDescription = FileVersionInfo.GetVersionInfo(path).FileDescription;
					if (fileDescription != null)
					{
						int length = fileDescription.Length;
						if (length > 0 && length <= 40)
						{
							return fileDescription.Trim();
						}
					}
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
			{
				AppLogger.Log("Start: no description for " + path + ": " + exception.Message);
			}
			string fileNameWithoutExtension = System.IO.Path.GetFileNameWithoutExtension(path);
			if (fileNameWithoutExtension.Length <= 0)
			{
				return path;
			}
			return char.ToUpper(fileNameWithoutExtension[0]) + fileNameWithoutExtension.Substring(1);
		}
	}
}
