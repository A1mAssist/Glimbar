using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private const int TileColumns = 6;
		private const int QuickAccessLimit = 6;
		private const int RecentAppLimit = 2;

		private void BuildHomeView(string? initialLetter = null)
		{
			_view = AppLauncherView.Home;
			_openedStartFolder = null;
			_startMenuItems = WindowsStartMenuCatalog.Build(_apps, _folderShortcuts);
			_showingLetterPicker = false;
			_rows.Clear();
			_rowIndex = -1;
			var home = new DockPanel();
			var header = CreateSectionHeader(GlimbarLocalization.Translate("Pinned"));
			DockPanel.SetDock(header, Dock.Top);
			home.Children.Add(header);
			var body = new StackPanel();
			if (_windowsStartPinnedApps.Count == 0)
			{
				string message = _windowsStartPins switch
				{
					null => "Loading…",
					{ IsAvailable: false } => "Windows Start pins are unavailable. Your apps are listed below.",
					_ => "Nothing pinned"
				};
				body.Children.Add(CreateDescriptionText(GlimbarLocalization.Translate(message)));
			}
			else
			{
				body.Children.Add(BuildWindowsPinnedTiles(_windowsStartPinnedApps));
			}
			FrameworkElement? selectedHeading = null;
			if (_apps.Count == 0)
				body.Children.Add(CreateDescriptionText(GlimbarLocalization.Translate("Loading your apps…")));
			else
				body.Children.Add(BuildAllAppsList(_startMenuItems, initialLetter, out selectedHeading));
			var quickAccess = BuildQuickAccess();
			if (quickAccess is not null)
			{
				DockPanel.SetDock(quickAccess, Dock.Bottom);
				home.Children.Add(quickAccess);
			}
			home.Children.Add(WrapInWheelScrollViewer(body));
			_contentHost.Content = home;
			ScrollToAppHeading(selectedHeading);
		}

		private UniformGrid BuildWindowsPinnedTiles(IReadOnlyList<InstalledApp> apps)
		{
			// Pinned tiles are visible as soon as the home view appears; finish every icon first
			// so the grid never fills in one tile at a time.
			for (int index = 0; index < apps.Count; index++)
				GetAppIcon(apps[index].ShellPath);
			var grid = new UniformGrid
			{
				Columns = TileColumns,
				VerticalAlignment = VerticalAlignment.Top,
				Background = System.Windows.Media.Brushes.Transparent
			};
			foreach (InstalledApp app in apps)
			{
				string path = app.ShellPath;
				string name = app.Name;
				Action open = () => LaunchApp(path);
				Border tile = CreateFolderTile(CreateAppTile(path, 34.0), name, open, () => ShowFolderItemMenu(path, name));
				grid.Children.Add(tile);
				_rows.Add(new AppLauncherRow(tile, open, null, TileColumns));
			}
			return grid;
		}

		private UniformGrid BuildFolderTiles(IReadOnlyList<string> entries, int parentFolderIndex)
		{
			var grid = new UniformGrid
			{
				Columns = TileColumns,
				VerticalAlignment = VerticalAlignment.Top,
				Background = System.Windows.Media.Brushes.Transparent
			};
			var tiles = new List<Border>(entries.Count);
			for (int index = 0; index < entries.Count; index++)
			{
				int tileIndex = index;
				string path = entries[index];
				Action open;
				Border tile;
				if (StartFolder.ParseEntry(path) is { } folder)
				{
					open = () => OpenFolderView(tileIndex);
					tile = CreateFolderTile(CreateFolderPreview(folder), folder.Name, open, () => ShowFolderPinMenu(tileIndex));
				}
				else
				{
					string title = ResolveTargetTitle(path);
					open = () => LaunchApp(path);
					tile = CreateFolderTile(CreateAppTile(path, 34.0), title, open, () => ShowFolderItemMenu(path, title, parentFolderIndex));
				}
				tiles.Add(tile);
				grid.Children.Add(tile);
				_rows.Add(new AppLauncherRow(tile, open, null, TileColumns));
			}
			if (parentFolderIndex < 0)
				AttachTileGridInteractions(grid, tiles);
			return grid;
		}

		private Border CreateFolderTile(FrameworkElement icon, string label, Action pressed, Action menu)
		{
			StackPanel stackPanel = new StackPanel
			{
				Width = 80.0
			};
			icon.HorizontalAlignment = HorizontalAlignment.Center;
			stackPanel.Children.Add(icon);
			stackPanel.Children.Add(new TextBlock
			{
				Text = label,
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 11.5,
				TextAlignment = TextAlignment.Center,
				TextTrimming = TextTrimming.CharacterEllipsis,
				Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
				MaxHeight = 32.0,
				TextWrapping = TextWrapping.Wrap
			});
			return CreateInteractiveRow(stackPanel, new Thickness(4.0, 12.0, 4.0, 8.0), label, pressed, menu);
		}

		private FrameworkElement CreateFolderPreview(StartFolder folder) => CreateFolderPreview(folder.Apps);

		private FrameworkElement CreateFolderPreview(IReadOnlyList<string> apps)
		{
			if (apps.Count == 1)
			{
				FrameworkElement single = CreateAppTile(apps[0], 22.0);
				single.HorizontalAlignment = HorizontalAlignment.Center;
				single.VerticalAlignment = VerticalAlignment.Center;
				return new Border
				{
					Width = 36.0,
					Height = 36.0,
					CornerRadius = new CornerRadius(10.0),
					Background = _rowHoverBackgroundBrush,
					BorderBrush = ControlBorderBrush,
					BorderThickness = new Thickness(1.0),
					Child = single
				};
			}
			UniformGrid uniformGrid = new UniformGrid
			{
				Columns = 2,
				Rows = 2,
				Margin = new Thickness(5.0)
			};
			foreach (string item in apps.Take(4))
			{
				FrameworkElement frameworkElement = CreateAppTile(item, 13.0);
				frameworkElement.Margin = new Thickness(1.5);
				uniformGrid.Children.Add(frameworkElement);
			}
			return new Border
			{
				Width = 36.0,
				Height = 36.0,
				CornerRadius = new CornerRadius(10.0),
				Background = _rowHoverBackgroundBrush,
				BorderBrush = ControlBorderBrush,
				BorderThickness = new Thickness(1.0),
				Child = uniformGrid
			};
		}

		private void OpenStartMenuFolder(StartMenuCatalogItem folder)
		{
			if (!folder.IsFolder || folder.Apps is null)
				return;
			_view = AppLauncherView.Folder;
			_folderIndex = -1;
			_openedStartFolder = folder;
			_rows.Clear();
			_rowIndex = -1;
			FrameworkElement header = CreateSectionHeader(folder.Name, GlimbarLocalization.Translate("Back"), () => BuildHomeView());
			var dockPanel = new DockPanel();
			DockPanel.SetDock(header, Dock.Top);
			dockPanel.Children.Add(header);
			dockPanel.Children.Add(IslandWindowHost.WrapInWheelScrollViewer(BuildStartFolderTiles(folder.Apps)));
			_contentHost.Content = dockPanel;
		}

		private UniformGrid BuildStartFolderTiles(IReadOnlyList<InstalledApp> apps)
		{
			var grid = new UniformGrid
			{
				Columns = TileColumns,
				VerticalAlignment = VerticalAlignment.Top,
				Background = System.Windows.Media.Brushes.Transparent
			};
			foreach (InstalledApp app in StartMenuAppAlphabet.Sort(apps, app => app.Name))
			{
				string path = app.ShellPath;
				string name = app.Name;
				Action open = () => LaunchApp(path);
				Border tile = CreateFolderTile(CreateAppTile(path, 34.0), name, open, () => ShowFolderItemMenu(path, name));
				grid.Children.Add(tile);
				_rows.Add(new AppLauncherRow(tile, open, null, TileColumns));
			}
			return grid;
		}

		private void ShowFolderPinMenu(int index)
		{
			ShowTrayMenu(Array.AsReadOnly<TrayMenuItem>(new TrayMenuItem[3]
			{
				new TrayMenuItem(1, GlimbarLocalization.Translate("Open")),
				new TrayMenuItem(2, GlimbarLocalization.Translate("Rename")),
				new TrayMenuItem(3, GlimbarLocalization.Translate("Ungroup"))
			}), command =>
			{
				switch (command)
				{
					case 1:
						OpenFolderView(index, false);
						break;
					case 2:
						OpenFolderView(index, focusName: true);
						break;
					case 3:
						UpdatePinnedFolders(PinnedFolderLayout.UngroupFolder(_pinnedFolders, index));
						break;
				}
			});
		}

		private void OpenFolderView(int index, bool focusName = false)
		{
			if (index < 0 || index >= _pinnedFolders.Count || StartFolder.ParseEntry(_pinnedFolders[index]) is not { } folder)
			{
				BuildHomeView();
				return;
			}
			_view = AppLauncherView.Folder;
			_folderIndex = index;
			_openedStartFolder = null;
			_rows.Clear();
			_rowIndex = -1;
			var nameBox = IslandWindowHost.CreateTextBox(folder.Name, 260.0);
			nameBox.FontSize = 14.0;
			nameBox.FontWeight = FontWeights.SemiBold;
			nameBox.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
			nameBox.BorderThickness = new Thickness(0.0);
			nameBox.Template = IslandWindowHost.CreateTextBoxTemplate(8.0);
			nameBox.ToolTip = GlimbarLocalization.Translate("Rename");
			nameBox.LostKeyboardFocus += delegate
			{
				CommitRename();
			};
			nameBox.PreviewKeyDown += (_, keyEvent) =>
			{
				if (keyEvent.Key == Key.Return)
				{
					keyEvent.Handled = true;
					CommitRename();
					_searchBox.Focus();
				}
			};
			StackPanel stackPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Right
			};
			stackPanel.Children.Add(IslandWindowHost.CreateTextButton(GlimbarLocalization.Translate("Ungroup"), (Action)(() =>
			{
				UpdatePinnedFolders(PinnedFolderLayout.UngroupFolder(_pinnedFolders, index));
			})));
			Button button = IslandWindowHost.CreateTextButton(GlimbarLocalization.Translate("Back"), () => BuildHomeView());
			button.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
			stackPanel.Children.Add(button);
			Grid element = new Grid
			{
				Margin = new Thickness(0.0, 0.0, 4.0, 10.0),
				Children = { nameBox, stackPanel }
			};
			nameBox.HorizontalAlignment = HorizontalAlignment.Left;
			DockPanel dockPanel = new DockPanel();
			DockPanel.SetDock(element, Dock.Top);
			dockPanel.Children.Add(element);
			dockPanel.Children.Add(IslandWindowHost.WrapInWheelScrollViewer((FrameworkElement)BuildFolderTiles(folder.Apps, index)));
			_contentHost.Content = dockPanel;
			if (focusName)
			{
				nameBox.Focus();
				nameBox.SelectAll();
			}

			void CommitRename()
			{
				string name = StartFolder.SanitizeName(nameBox.Text);
				if (name.Length > 0 && name != folder.Name)
					UpdatePinnedFolders(PinnedFolderLayout.RenameFolder(_pinnedFolders, index, name));
			}
		}

		private FrameworkElement? BuildQuickAccess()
		{
			var recommendations = new List<(string Path, string Title, string Subtitle, bool IsApp)>();
			foreach (string recentPath in _recentAppPaths.Where(path => _apps.Any(app => IsSamePath(app.ShellPath, path))).Take(RecentAppLimit))
				recommendations.Add((recentPath, ResolveTargetTitle(recentPath), GlimbarLocalization.Translate("Recently opened"), true));
			foreach (var file in _recentFiles.Take(QuickAccessLimit - recommendations.Count))
				recommendations.Add((file.Path, file.Name, FormatRelativeTime(file.When), false));
			if (recommendations.Count == 0)
				return null;

			var grid = new UniformGrid
			{
				Columns = 2,
				VerticalAlignment = VerticalAlignment.Top
			};
			foreach (var (path, title, subtitle, isApp) in recommendations)
			{
				DockPanel dockPanel = new DockPanel();
				FrameworkElement frameworkElement = CreateAppTile(path, 28.0);
				frameworkElement.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
				DockPanel.SetDock(frameworkElement, Dock.Left);
				dockPanel.Children.Add(frameworkElement);
				StackPanel stackPanel = new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Center
				};
				stackPanel.Children.Add(new TextBlock
				{
					Text = title,
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 12.5,
					TextTrimming = TextTrimming.CharacterEllipsis
				});
				stackPanel.Children.Add(new TextBlock
				{
					Text = subtitle,
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 11.0,
					Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
				});
				dockPanel.Children.Add(stackPanel);
				Action open = () => LaunchApp(path, remember: isApp);
				Action? menu = isApp ? () => ShowFolderItemMenu(path, title) : null;
				var row = CreateInteractiveRow(dockPanel, new Thickness(10.0, 8.0, 10.0, 8.0), title, open, menu);
				grid.Children.Add(row);
				_rows.Add(new AppLauncherRow(row, open, null, 2));
			}
			var section = new DockPanel { Margin = new Thickness(0.0, 14.0, 0.0, 0.0) };
			var header = CreateSectionHeader(GlimbarLocalization.Translate("Recommended"));
			DockPanel.SetDock(header, Dock.Top);
			section.Children.Add(header);
			section.Children.Add(grid);
			return section;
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
			return timestamp.ToString("d MMM", CultureInfo.CurrentCulture);
		}

		private void ShowFolderItemMenu(string path, string title, int parentFolderIndex = -1)
		{
			List<TrayMenuItem> list = new List<TrayMenuItem>();
			if (LaunchTargetClassifier.CanRunAsAdministrator(path))
			{
				list.Add(new TrayMenuItem(4, GlimbarLocalization.Translate("Run as administrator")));
			}
			list.Add(new TrayMenuItem(2, GlimbarLocalization.Translate("Pin to taskbar"), false, !(_settings.TaskbarPins ?? Array.Empty<TaskbarPin>()).Any((TaskbarPin pin) => IsSamePath(pin.Path, path))));
			if (AppTargetResolver.IsResolvableTarget(path))
			{
				list.Add(new TrayMenuItem(5, GlimbarLocalization.Translate("Open file location")));
			}
			if (IsValidShellTarget(path))
			{
				list.Add(new TrayMenuItem(6, GlimbarLocalization.Translate("Uninstall")));
			}
			ShowTrayMenu(list, command =>
			{
				switch (command)
				{
					case 2:
						Actions.PinToTaskbar(path, title);
						break;
					case 4:
						Actions.LaunchAsAdmin(path);
						HideWithoutForegroundRestore();
						break;
					case 5:
						Actions.OpenFileLocation(path, title);
						HideWithoutForegroundRestore();
						break;
					case 6:
						Actions.Uninstall(path);
						HideWithoutForegroundRestore();
						break;
				}
			});
		}

		private void ShowTrayMenu(IReadOnlyList<TrayMenuItem> items, Action<int> selected)
		{
			_launcherDragActive = true;
			IslandWindowHost.ShowTrayMenu(_settings, items, selected, (Action?)ReactivateWindow, ((int Left, int Top, int Right, int Bottom)?)null);
		}

		private void ToggleStartPin(string path, bool wasPinned)
		{
			UpdatePinnedFolders(wasPinned
				? PinnedFolderLayout.RemoveApp(_pinnedFolders, path)
				: Array.AsReadOnly<string>([.. _pinnedFolders, path]));
		}

		private void UpdatePinnedFolders(IReadOnlyList<string> folderIds)
		{
			_pinnedFolders = folderIds.ToList();
			Actions.SavePins(Array.AsReadOnly<string>(_pinnedFolders.ToArray()));
			RefreshCurrentView();
		}
	}
}
