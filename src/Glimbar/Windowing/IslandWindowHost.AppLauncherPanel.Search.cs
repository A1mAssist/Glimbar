using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private const int MaxAppResults = 7;
		private const int MaxFileResults = 4;
		private const int MaxEverythingResults = 4;
		private const int EverythingQueryLimit = 12;
		private const int EverythingSearchDelayMs = 90;
		private const int MinimumCommandQueryLength = 3;
		private const double DetailsPanelWidth = 236.0;
		private const string WebSearchPrefix = "https://www.google.com/search?q=";
		private const char LeftToRightMark = '\u200e';
		private bool _searchSelectionUserMoved;

		private void BuildSearchResults(bool preserveSelection = false)
		{
			AppEntry? previousSelection = null;
			if (preserveSelection && _searchSelectionUserMoved && _rowIndex >= 0 && _rowIndex < _rows.Count)
				previousSelection = _rows[_rowIndex].Item;
			string query = _searchBox.Text.Trim();
			_statusText.Visibility = ((_searchBox.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
			if (query.Length == 0)
			{
				_searchSelectionUserMoved = false;
				CancelEverythingSearch();
				_everythingRequestedQuery = "";
				_everythingFilesQuery = "";
				_everythingFiles = [];
				if (_view == AppLauncherView.Search)
				{
					BuildHomeView();
				}
				return;
			}
			RequestEverythingSearch(query);
			_view = AppLauncherView.Search;
			_showingLetterPicker = false;
			_expandedFolderRows.Clear();
			_rows.Clear();
			_rowIndex = -1;
			var apps = AppNameMatcher.SearchByRelevance(_apps.Concat(GetFilteredStartMenuApps()), app => app.Name, query, app => app.ShellPath)
				.Take(MaxAppResults).Select(CreateInstalledAppEntry).ToList();
			var pages = SettingsPageIndex.FindPages(_settingsPages ?? Array.Empty<SettingsPage>(), query).Select(CreateSettingsPageEntry).ToList();
			var recentMatches = _recentFiles.Where(file => AppNameMatcher.ContainsIgnoreCase(file.Name, query)).Take(MaxFileResults).ToList();
			var files = recentMatches.Select(CreateRecentFileEntry).ToList();
			var everythingFiles = new List<AppEntry>();
			if (_settings.EverythingSearch && _everythingFilesQuery == query)
			{
				var recentPaths = recentMatches.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
				foreach (var file in _everythingFiles)
				{
					if (everythingFiles.Count >= MaxEverythingResults)
						break;
					if (recentPaths.Contains(file.Path))
						continue;
					everythingFiles.Add(CreateEverythingFileEntry(file));
				}
			}
			var commands = CreatePowerEntries(query);
			AppEntry? best = G15NumberFormat.EvaluateExpression(query) is { } number
				? CreateCopyNumberEntry(number)
				: apps.FirstOrDefault() ?? pages.FirstOrDefault() ?? files.FirstOrDefault() ?? everythingFiles.FirstOrDefault();
			var results = new StackPanel();
			if (best is not null)
			{
				results.Children.Add(CreateSectionHeader(GlimbarLocalization.Translate("Best match"), null, null, 0.0));
				results.Children.Add(CreateEntryRow(best, true));
			}
			AddGroup("Apps", apps);
			AddGroup("Settings", pages);
			AddGroup("Files", files);
			AddGroup("Everything results", everythingFiles);
			AddGroup("Commands", commands);
			AddGroup("Search", [CreateUrlEntry(query), CreateFolderEntry(query)]);
			if (apps.Count == 0 && _apps.Count == 0)
				results.Children.Insert(0, CreateDescriptionText(GlimbarLocalization.Translate("Loading your apps…")));

			void AddGroup(string title, IEnumerable<AppEntry> items)
			{
				bool hasHeader = false;
				foreach (var item in items)
				{
					if (ReferenceEquals(item, best))
						continue;
					if (!hasHeader)
					{
						results.Children.Add(CreateSectionHeader(GlimbarLocalization.Translate(title), null, null, 12.0));
						hasHeader = true;
					}
					results.Children.Add(CreateEntryRow(item));
				}
			}

			_detailsPanel = new Border
			{
				Width = DetailsPanelWidth,
				CornerRadius = new CornerRadius(12.0),
				Background = _rowHoverBackgroundBrush,
				Padding = new Thickness(18.0),
				Margin = new Thickness(14.0, 0.0, 0.0, 0.0),
				VerticalAlignment = VerticalAlignment.Top
			};
			DockPanel dockPanel = new DockPanel();
			DockPanel.SetDock(_detailsPanel, Dock.Right);
			dockPanel.Children.Add(_detailsPanel);
			dockPanel.Children.Add(IslandWindowHost.WrapInWheelScrollViewer(results));
			_contentHost.Content = dockPanel;
			int targetRow = previousSelection is null
				? -1
				: _rows.FindIndex(row => row.Item is { } item && SameSearchItem(item, previousSelection));
			if (targetRow < 0)
				targetRow = _rows.FindIndex(row => row.Item?.Kind != GlimbarLocalization.Translate("Command"));
			if (targetRow >= 0)
			{
				SelectRow(targetRow, bringIntoView: false);
			}
			else
			{
				ShowDetailsPanel((AppEntry?)null);
			}
			if (!preserveSelection)
				_searchSelectionUserMoved = false;
		}

		private static bool SameSearchItem(AppEntry left, AppEntry right) =>
			left.Kind == right.Kind && left.Name == right.Name && left.Path == right.Path;

		private void RequestEverythingSearch(string query)
		{
			if (!_settings.EverythingSearch)
			{
				CancelEverythingSearch();
				_everythingRequestedQuery = "";
				_everythingFilesQuery = "";
				_everythingFiles = [];
				return;
			}
			if (_everythingRequestedQuery == query)
				return;
			CancelEverythingSearch();
			_everythingRequestedQuery = query;
			_everythingFilesQuery = "";
			_everythingFiles = [];
			SearchEverythingAsync(query);
		}

		private void CancelEverythingSearch()
		{
			var cancellation = _everythingSearchCancellation;
			_everythingSearchCancellation = null;
			cancellation?.Cancel();
		}

		private async void SearchEverythingAsync(string query)
		{
			var cancellation = new CancellationTokenSource();
			_everythingSearchCancellation = cancellation;
			CancellationToken token = cancellation.Token;
			try
			{
				await Task.Delay(EverythingSearchDelayMs, token);
				IReadOnlyList<EverythingFileResult> files = await Task.Run(() =>
					_everythingFileSearch.Search(query, EverythingQueryLimit, token));
				if (token.IsCancellationRequested)
					return;
				_everythingFiles = files;
				_everythingFilesQuery = query;
				if (_view == AppLauncherView.Search && _searchBox.Text.Trim() == query)
					BuildSearchResults(preserveSelection: true);
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception error)
			{
				AppLogger.Log("Start: Everything file search failed: " + error.Message);
			}
			finally
			{
				if (ReferenceEquals(_everythingSearchCancellation, cancellation))
					_everythingSearchCancellation = null;
				cancellation.Dispose();
			}
		}

		private Border CreateEntryRow(AppEntry entry, bool large = false)
		{
			DockPanel dockPanel = new DockPanel();
			var icon = CreateEntryIcon(entry, large ? 26 : 18, large ? 32 : 22);
			icon.Margin = new Thickness(2.0, 0.0, large ? 14 : 12, 0.0);
			icon.VerticalAlignment = VerticalAlignment.Center;
			DockPanel.SetDock(icon, Dock.Left);
			dockPanel.Children.Add(icon);
			StackPanel stackPanel = new StackPanel
			{
				VerticalAlignment = VerticalAlignment.Center
			};
			stackPanel.Children.Add(new TextBlock
			{
				Text = entry.Name,
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = (large ? 14.5 : 13.0),
				FontWeight = (large ? FontWeights.SemiBold : FontWeights.Normal),
				TextTrimming = TextTrimming.CharacterEllipsis
			});
			if (large)
			{
				stackPanel.Children.Add(new TextBlock
				{
					Text = entry.Kind,
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 11.5,
					Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
				});
			}
			dockPanel.Children.Add(stackPanel);
			Action? menu = entry.Kind == GlimbarLocalization.Translate("App") && entry.Path is { } path
				? () => ShowFolderItemMenu(path, entry.Name, -1)
				: null;
			Border border = CreateInteractiveRow(dockPanel, large ? new Thickness(10.0, 10.0, 10.0, 10.0) : new Thickness(10.0, 7.0, 10.0, 7.0), entry.Name, entry.Open, menu);
			_rows.Add(new AppLauncherRow(border, entry.Open, entry));
			return border;
		}

		private FrameworkElement CreateEntryIcon(AppEntry entry, double glyphSize, double tileSize) =>
			entry.Glyph is { } glyph
				? CreateGlimbarIconShape(glyph, glyphSize, _primaryTextBrush)
				: CreateAppTile(entry.Path ?? "", tileSize);

		private void ShowDetailsPanel(AppEntry? entry)
		{
			if (_detailsPanel == null)
			{
				return;
			}
			if (entry is null)
			{
				_detailsPanel.Visibility = Visibility.Collapsed;
				return;
			}
			_detailsPanel.Visibility = Visibility.Visible;
			StackPanel stackPanel = new StackPanel();
			var icon = CreateEntryIcon(entry, 44.0, 56.0);
			icon.HorizontalAlignment = HorizontalAlignment.Center;
			icon.Margin = new Thickness(0.0, 6.0, 0.0, 12.0);
			stackPanel.Children.Add(icon);
			stackPanel.Children.Add(new TextBlock
			{
				Text = entry.Name,
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 15.0,
				FontWeight = FontWeights.SemiBold,
				TextAlignment = TextAlignment.Center,
				TextWrapping = TextWrapping.Wrap
			});
			stackPanel.Children.Add(new TextBlock
			{
				Text = entry.Kind,
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 12.0,
				TextAlignment = TextAlignment.Center,
				Margin = new Thickness(0.0, 3.0, 0.0, 14.0)
			});
			stackPanel.Children.Add(new Border
			{
				Height = 1.0,
				Background = _rowSelectedBackgroundBrush,
				Margin = new Thickness(-18.0, 0.0, -18.0, 8.0)
			});
			foreach (var (label, execute) in entry.Acts)
			{
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = label,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 12.5,
						Margin = new Thickness(10.0, 7.0, 10.0, 7.0)
					},
					HorizontalContentAlignment = HorizontalAlignment.Left,
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate()
				};
				button.Click += (_, _) => execute();
				stackPanel.Children.Add(button);
			}
			_detailsPanel.Child = stackPanel;
		}

		private AppEntry CreateInstalledAppEntry(InstalledApp app)
		{
			List<(string, Action)> list = new List<(string, Action)> { (GlimbarLocalization.Translate("Open"), () =>
			{
				LaunchApp(app.ShellPath);
			}) };
			if (LaunchTargetClassifier.CanRunAsAdministrator(app.ShellPath))
			{
				list.Add((GlimbarLocalization.Translate("Run as administrator"), () =>
				{
					Actions.LaunchAsAdmin(app.ShellPath);
					HideWithoutForegroundRestore();
				}
				));
			}
			if (AppTargetResolver.IsResolvableTarget(app.ShellPath))
			{
				list.Add((GlimbarLocalization.Translate("Open file location"), () =>
				{
					Actions.OpenFileLocation(app.ShellPath, app.Name);
					HideWithoutForegroundRestore();
				}
				));
			}
			if (!(_settings.TaskbarPins ?? Array.Empty<TaskbarPin>()).Any((TaskbarPin pin) => IsSamePath(pin.Path, app.ShellPath)))
			{
				list.Add((GlimbarLocalization.Translate("Pin to taskbar"), () =>
				{
					Actions.PinToTaskbar(app.ShellPath, app.Name);
				}
				));
			}
			if (IsValidShellTarget(app.ShellPath))
			{
				list.Add((GlimbarLocalization.Translate("Uninstall"), () =>
				{
					Actions.Uninstall(app.ShellPath);
					HideWithoutForegroundRestore();
				}
				));
			}
			return new AppEntry(GlimbarLocalization.Translate("App"), app.Name, app.ShellPath, () =>
			{
				LaunchApp(app.ShellPath);
			}, list);
		}

		private AppEntry CreateSettingsPageEntry(SettingsPage page)
		{
			void Open() => LaunchApp(page.Link);
			return new AppEntry(GlimbarLocalization.Translate("System settings"), page.Name,
				"shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel",
				Open, [(GlimbarLocalization.Translate("Open"), Open)]);
		}

		private AppEntry CreateRecentFileEntry(RecentFile file)
		{
			void Open() => LaunchApp(file.Path);
			return new AppEntry(GlimbarLocalization.Translate("File") + " · " + FormatRelativeTime(file.When),
				file.Name, file.Path, Open, [(GlimbarLocalization.Translate("Open"), Open)]);
		}

		private static string FormatRelativeTime(DateTime timestamp)
		{
			TimeSpan timeSpan = DateTime.Now - timestamp;
			if (timeSpan < TimeSpan.FromMinutes(1L))
			{
				return GlimbarLocalization.Translate("Just now");
			}
			if (timeSpan < TimeSpan.FromHours(1))
			{
				return GlimbarLocalization.TranslateFormat("{0} min ago", (int)timeSpan.TotalMinutes);
			}
			if (timeSpan < TimeSpan.FromHours(24) && timestamp.Date == DateTime.Today)
			{
				return GlimbarLocalization.TranslateFormat("{0} h ago", (int)timeSpan.TotalHours);
			}
			if (timestamp.Date == DateTime.Today.AddDays(-1.0))
			{
				return GlimbarLocalization.Translate("Yesterday");
			}
			return timestamp.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture);
		}

		private AppEntry CreateEverythingFileEntry(EverythingFileResult file)
		{
			void Open() => LaunchApp(file.Path);
			void Reveal()
			{
				Actions.OpenFileLocation(file.Path, file.Name);
				HideWithoutForegroundRestore();
			}
			return new AppEntry(GlimbarLocalization.Translate("File"),
				file.Name, file.Path, Open,
				[(GlimbarLocalization.Translate("Open"), Open), (GlimbarLocalization.Translate("Open file location"), Reveal)]);
		}

		private AppEntry CreateCopyNumberEntry(double value)
		{
			string answer = G15NumberFormat.FormatResult(value);
			void CopyAnswer()
			{
				try
				{
					Clipboard.SetText(answer);
				}
				catch (ExternalException exception)
				{
					AppLogger.Log("Start: the answer did not copy (" + exception.Message + ")");
				}
				Hide();
			}

			return new AppEntry(GlimbarLocalization.Translate("Calculator") + " · " + GlimbarLocalization.Translate("Enter copies it"),
				WrapBidiText("= " + answer), null, CopyAnswer, [(GlimbarLocalization.Translate("Copy"), CopyAnswer)], GlimbarIcon.Calculator);
		}

		private static string WrapBidiText(string text)
		{
			if (!GlimbarLocalization.CurrentLanguage.RightToLeft || BidiTextSegmenter.ContainsRightToLeft(text))
			{
				return text;
			}
			return LeftToRightMark + text + LeftToRightMark;
		}

		private void UpdateSearchFlowDirection()
		{
			bool useLeftToRight = GlimbarLocalization.CurrentLanguage.RightToLeft && _searchBox.Text.Length > 0 && !BidiTextSegmenter.ContainsRightToLeft(_searchBox.Text);
			var flowDirection = useLeftToRight ? FlowDirection.LeftToRight : _window.FlowDirection;
			if (_searchBox.FlowDirection != flowDirection)
			{
				_searchBox.FlowDirection = flowDirection;
				_searchBox.TextAlignment = (useLeftToRight ? TextAlignment.Right : TextAlignment.Left);
				_searchBox.Padding = (useLeftToRight ? new Thickness(14.0, 11.0, 40.0, 11.0) : new Thickness(40.0, 11.0, 14.0, 11.0));
			}
		}

		private AppEntry CreateUrlEntry(string query)
		{
			string target = WebSearchPrefix + Uri.EscapeDataString(query);
			void Open() => LaunchApp(target);
			return new AppEntry(GlimbarLocalization.Translate("Web"),
				GlimbarLocalization.TranslateFormat("Search the web for “{0}”", WrapBidiText(query)),
				null, Open, [(GlimbarLocalization.Translate("Open"), Open)], GlimbarIcon.Globe);
		}

		private AppEntry CreateFolderEntry(string query)
		{
			string folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			string target = "search-ms:query=" + Uri.EscapeDataString(query) + "&crumb=location:" + Uri.EscapeDataString(folder);
			void Open() => LaunchApp(target);
			return new AppEntry(GlimbarLocalization.Translate("File Explorer"),
				GlimbarLocalization.TranslateFormat("Search files for “{0}”", WrapBidiText(query)),
				null, Open, [(GlimbarLocalization.Translate("Open"), Open)], GlimbarIcon.Folder);
		}

		private List<AppEntry> CreatePowerEntries(string query)
		{
			if (query.Length < MinimumCommandQueryLength)
				return [];

			(StartPower Power, string Name, string[] Words, GlimbarIcon Glyph)[] commands =
			[
				(StartPower.Lock, GlimbarLocalization.Translate("Lock"), ["lock"], GlimbarIcon.Lock),
				(StartPower.SignOut, GlimbarLocalization.Translate("Sign out"),
					["sign out", "signout", "log off", "logoff", "log out", "logout"], GlimbarIcon.LogOut),
				(StartPower.Sleep, GlimbarLocalization.Translate("Sleep"), ["sleep"], GlimbarIcon.Moon),
				(StartPower.Restart, GlimbarLocalization.Translate("Restart"), ["restart", "reboot"], GlimbarIcon.Refresh),
				(StartPower.ShutDown, GlimbarLocalization.Translate("Shut down"),
					["shut down", "shutdown", "power off", "turn off"], GlimbarIcon.Power)
			];

			var entries = new List<AppEntry>();
			foreach (var command in commands)
			{
				if (!AppNameMatcher.StartsWithIgnoreCase(command.Name, query) &&
					!command.Words.Any(word => word.StartsWith(query, StringComparison.OrdinalIgnoreCase)))
					continue;

				void Execute()
				{
					HideWithoutForegroundRestore();
					Actions.Power(command.Power);
				}
				entries.Add(new AppEntry(GlimbarLocalization.Translate("Command"), command.Name,
					null, Execute, [(command.Name, Execute)], command.Glyph));
			}
			return entries;
		}
	}
}
