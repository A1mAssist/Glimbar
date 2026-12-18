using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed partial class AppLauncherPanel
{
		private bool _appsLoaded;

		private bool _shortcutsLoaded;

		private void ReloadCatalog()
		{
			IReadOnlyList<string> startPins = _settings.StartPins ?? Array.Empty<string>();
			if (!_pinnedFolders.SequenceEqual(startPins))
				_pinnedFolders = startPins.ToList();
			if (_openedStartFolder != null)
				CollapseExpandedStartFolder(restoreSelection: false);
			IReadOnlyList<InstalledApp> latestApps = _catalog.Apps ?? _installedApps ?? Array.Empty<InstalledApp>();
			bool appsChanged = latestApps.Count > 0 && !_apps.SequenceEqual(latestApps);
			if (appsChanged)
				_apps = latestApps.ToList();
			IReadOnlyList<StartFolderShortcut> latestShortcuts = _catalog.Shortcuts.Count > 0 ? _catalog.Shortcuts : _folderShortcuts;
			bool shortcutsChanged = !_folderShortcuts.SequenceEqual(latestShortcuts);
			if (shortcutsChanged)
				_folderShortcuts = latestShortcuts;
			if (!ReferenceEquals(_recentFiles, _catalog.RecentFiles) && !_recentFiles.SequenceEqual(_catalog.RecentFiles))
				_recentFiles = _catalog.RecentFiles;
			_appsLoaded = _catalog.Apps != null || _installedApps != null;
			_shortcutsLoaded = _catalog.Shortcuts.Count > 0;
			if (appsChanged || shortcutsChanged)
				ResolveWindowsStartPinnedApps();
			_pressedRow = null;
			if (_searchBox.Text.Length > 0)
			{
				// TextChanged updates the empty-query state; return to Home with the cached view.
				_view = AppLauncherView.Home;
				_searchBox.Clear();
			}
			BuildHomeView();
		}

		/// <summary>
		/// Refreshes catalog data after the window has settled, using shared in-flight
		/// guards and cool-downs so repeated opens do not restart expensive shell reads.
		/// </summary>
		private void StartCatalogWatchers()
		{
			long now = Environment.TickCount64;
			if (_catalog.Apps == null || now - Volatile.Read(ref _catalog.AppsRefreshedAt) >= (long)AppLauncherCatalog.AppsRefreshInterval.TotalMilliseconds)
				RefreshInstalledApps();
			if (_catalog.Shortcuts.Count == 0 || now - Volatile.Read(ref _catalog.ShortcutsRefreshedAt) >= (long)AppLauncherCatalog.ShortcutsRefreshInterval.TotalMilliseconds)
				RefreshStartShortcuts();
			RefreshWindowsStartPins(invalidateCache: false);
			if (_recentFiles.Count == 0 || now - Volatile.Read(ref _catalog.RecentFilesRefreshedAt) >= (long)AppLauncherCatalog.RecentFilesRefreshInterval.TotalMilliseconds)
				RefreshRecentFiles();
		}

		private void RefreshInstalledApps()
		{
			if (Interlocked.CompareExchange(ref _catalog.AppsRefreshInFlight, 1, 0) != 0)
				return;
			RunOnDedicatedThread(_window.Dispatcher, () =>
			{
				IReadOnlyList<InstalledApp> apps = InstalledAppCatalog.GetInstalledApps();
				Volatile.Write(ref _catalog.AppsRefreshedAt, Environment.TickCount64);
				return apps;
			}, OnInstalledAppsRefreshed, "Start's apps", () => Volatile.Write(ref _catalog.AppsRefreshInFlight, 0));
		}

		private void OnInstalledAppsRefreshed(IReadOnlyList<InstalledApp> installedApps)
		{
			Volatile.Write(ref _catalog.AppsRefreshInFlight, 0);
			if (installedApps.Count == 0)
				return;
			_catalog.Apps = installedApps;
			_services.SetInstalledApps(installedApps);
			if (_apps.SequenceEqual(installedApps))
				return;
			_apps = installedApps.ToList();
			_appsLoaded = true;
			ResolveWindowsStartPinnedApps();
			LogCatalogSummary();
			RequestViewRefresh();
		}

		private void RefreshStartShortcuts()
		{
			if (Interlocked.CompareExchange(ref _catalog.ShortcutsRefreshInFlight, 1, 0) != 0)
				return;
			RunOnDedicatedThread(_window.Dispatcher, () =>
			{
				IReadOnlyList<StartFolderShortcut> shortcuts = RecentShortcutScanner.ScanStartMenuShortcuts();
				Volatile.Write(ref _catalog.ShortcutsRefreshedAt, Environment.TickCount64);
				return shortcuts;
			}, OnStartShortcutsRefreshed, "Start's folders", () => Volatile.Write(ref _catalog.ShortcutsRefreshInFlight, 0));
		}

		private void OnStartShortcutsRefreshed(IReadOnlyList<StartFolderShortcut> folderShortcuts)
		{
			Volatile.Write(ref _catalog.ShortcutsRefreshInFlight, 0);
			_catalog.Shortcuts = folderShortcuts;
			_shortcutsLoaded = true;
			if (_folderShortcuts.SequenceEqual(folderShortcuts))
				return;
			_folderShortcuts = folderShortcuts;
			ResolveWindowsStartPinnedApps();
			LogCatalogSummary();
			RequestViewRefresh();
		}

		private void RefreshRecentFiles()
		{
			if (Interlocked.CompareExchange(ref _catalog.RecentFilesRefreshInFlight, 1, 0) != 0)
				return;
			RunOnDedicatedThread(_window.Dispatcher, () =>
			{
				IReadOnlyList<RecentFile> files = RecentFilesReader.GetRecentFiles(60);
				Volatile.Write(ref _catalog.RecentFilesRefreshedAt, Environment.TickCount64);
				return files;
			}, OnRecentFilesRefreshed, "Start's recent files", () => Volatile.Write(ref _catalog.RecentFilesRefreshInFlight, 0));
		}

		private void OnRecentFilesRefreshed(IReadOnlyList<RecentFile> recentFiles)
		{
			Volatile.Write(ref _catalog.RecentFilesRefreshInFlight, 0);
			_catalog.RecentFiles = recentFiles;
			if (_recentFiles.SequenceEqual(recentFiles))
				return;
			_recentFiles = recentFiles;
			if (IsOpen && _view == AppLauncherView.Search)
				BuildSearchResults(preserveSelection: true);
		}

		private void RequestWindowsSettingsPages()
		{
			long now = Environment.TickCount64;
			if (_settingsPages != null &&
				now - Volatile.Read(ref _catalog.SettingsPagesRefreshedAt) < (long)AppLauncherCatalog.SettingsPagesRefreshInterval.TotalMilliseconds)
				return;
			if (Interlocked.CompareExchange(ref _catalog.SettingsPagesRefreshInFlight, 1, 0) != 0)
				return;
			RunOnDedicatedThread(_window.Dispatcher, WindowsSettingsCatalog.LoadPages, pages =>
			{
				Volatile.Write(ref _catalog.SettingsPagesRefreshInFlight, 0);
				_catalog.SettingsPages = pages;
				_services.SetSettingsPages(pages);
				Volatile.Write(ref _catalog.SettingsPagesRefreshedAt, Environment.TickCount64);
				if (IsOpen && _view == AppLauncherView.Search && _searchBox.Text.Trim().Length > 0)
					BuildSearchResults(preserveSelection: true);
			}, "Start's settings", () => Volatile.Write(ref _catalog.SettingsPagesRefreshInFlight, 0));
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
			bool availabilityChanged = _windowsStartPins?.IsAvailable != snapshot.IsAvailable;
			bool pinsChanged = _windowsStartPins == null || !_windowsStartPins.Pins.SequenceEqual(snapshot.Pins);
			if (availabilityChanged || pinsChanged)
			{
				_windowsStartPins = snapshot;
				ResolveWindowsStartPinnedApps();
				if (IsOpen && _view == AppLauncherView.Home)
					RequestViewRefresh();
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

		private bool ResolveWindowsStartPinnedApps()
		{
			if (_windowsStartPins is not { IsAvailable: true } layout)
				return false;
			IReadOnlyList<InstalledApp> resolved = WindowsStartMenuLayoutReader.ResolvePinnedApps(layout.Pins, _apps, _folderShortcuts);
			bool changed = !_windowsStartPinnedApps.SequenceEqual(resolved);
			if (changed)
				_windowsStartPinnedApps = resolved;
			if (_appsLoaded && _shortcutsLoaded)
				WindowsStartPinsStore.Keep(layout, resolved);
			return changed;
		}

		private void RequestViewRefresh()
		{
			if (!IsOpen)
				return;
			if (!_contentReady || _renderingHandler != null)
			{
				_refreshPending = true;
				return;
			}
			if (_refreshScheduled)
				return;
			_refreshScheduled = true;
			int showId = _showId;
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
			{
				if (showId != _showId)
					return;
				_refreshScheduled = false;
				if (!IsOpen)
					return;
				if (!_contentReady || _renderingHandler != null)
				{
					_refreshPending = true;
					return;
				}
				RefreshCurrentView();
			}));
		}

		private void OnOpenSettled()
		{
			if (!IsOpen)
				return;
			_contentReady = true;
			if (_refreshPending)
			{
				_refreshPending = false;
				RequestViewRefresh();
			}
			if (_catalogWatchersPending)
			{
				_catalogWatchersPending = false;
				_window.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
				{
					if (IsOpen)
						StartCatalogWatchers();
				}));
			}
		}

		private void RefreshCurrentView()
		{
			int previousIndex = _rowIndex;
			switch (_view)
			{
				case AppLauncherView.Search:
					BuildSearchResults();
					break;
				case AppLauncherView.Folder:
					OpenFolderView(_folderIndex, false);
					break;
				default:
					BuildHomeView(resetScroll: _showingLetterPicker);
					break;
			}
			if (previousIndex >= 0 && previousIndex < _rows.Count && _view != AppLauncherView.Search)
				SelectRow(previousIndex, false);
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
