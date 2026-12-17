using System;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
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

		private void BuildHomeView(string? initialLetter = null)
		{
			_view = AppLauncherView.Home;
			_startMenuItems = WindowsStartMenuCatalog.Build(_apps, _folderShortcuts);
			_showingLetterPicker = false;
			_expandedFolderRows.Clear();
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
			if (_openedStartFolder is { } opened &&
				string.Equals(opened.Name, folder.Name, StringComparison.CurrentCultureIgnoreCase))
			{
				_openedStartFolder = null;
			}
			else
			{
				_openedStartFolder = folder;
			}
			UpdateExpandedFolderRows(folder);
		}

		private void UpdateExpandedFolderRows(StartMenuCatalogItem folder)
		{
			CollapseExpandedFolderRows();

			if (_openedStartFolder is null)
				return;
			if (_startMenuItems.FirstOrDefault(item =>
				item.IsFolder && string.Equals(item.Name, folder.Name, StringComparison.CurrentCultureIgnoreCase)) is not { } current ||
				current.Apps is not { } folderApps)
				return;

			int folderRowIndex = FindFolderRowIndex(folder);
			if (folderRowIndex < 0)
				return;

			Border folderRow = _rows[folderRowIndex].Row;
			if (folderRow.Parent is not StackPanel appList)
				return;
			int listAnchor = appList.Children.IndexOf(folderRow);
			if (listAnchor < 0)
				return;

			foreach (InstalledApp folderApp in StartMenuAppAlphabet.Sort(folderApps, app => app.Name))
			{
				var content = new StackPanel
				{
					Orientation = Orientation.Horizontal
				};
				FrameworkElement icon = CreateAppTile(folderApp.ShellPath, 24.0);
				icon.Margin = new Thickness(14.0, 0.0, 12.0, 0.0);
				icon.VerticalAlignment = VerticalAlignment.Center;
				content.Children.Add(icon);
				content.Children.Add(new TextBlock
				{
					Text = folderApp.Name,
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 13.0,
					VerticalAlignment = VerticalAlignment.Center,
					TextTrimming = TextTrimming.CharacterEllipsis
				});
				string path = folderApp.ShellPath;
				string name = folderApp.Name;
				Action open = () => LaunchApp(path);
				var row = CreateInteractiveRow(content, new Thickness(6.0, 7.0, 10.0, 7.0), name, open,
					() => ShowFolderItemMenu(path, name));
				_expandedFolderRows.Add(row);
				listAnchor++;
				appList.Children.Insert(listAnchor, row);
				_rows.Insert(++folderRowIndex, new AppLauncherRow(row, open));
			}
		}

		private void CollapseExpandedFolderRows()
		{
			if (_expandedFolderRows.Count == 0)
				return;
			foreach (Border row in _expandedFolderRows)
			{
				if (row.Parent is StackPanel appList)
					appList.Children.Remove(row);
			}
			_rows.RemoveAll(expanded => _expandedFolderRows.Contains(expanded.Row));
			_expandedFolderRows.Clear();
		}

		private int FindFolderRowIndex(StartMenuCatalogItem folder)
		{
			for (int index = 0; index < _rows.Count; index++)
			{
				if (_rows[index].Row.Child is StackPanel { Orientation: Orientation.Horizontal } panel &&
					panel.Children.Count >= 2 &&
					panel.Children[1] is TextBlock textBlock &&
					textBlock.FontWeight == FontWeights.SemiBold &&
					string.Equals(textBlock.Text, folder.Name, StringComparison.CurrentCultureIgnoreCase))
				{
					return index;
				}
			}
			return -1;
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
			_expandedFolderRows.Clear();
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

		private void ShowFolderItemMenu(string path, string title, int parentFolderIndex = -1)
		{
			List<TrayMenuItem> list = new List<TrayMenuItem>();
			if (IsStartPinned(path))
			{
				list.Add(new TrayMenuItem(7, GlimbarLocalization.Translate("Unpin from Start")));
			}
			if (LaunchTargetClassifier.CanRunAsAdministrator(path))
			{
				list.Add(new TrayMenuItem(4, GlimbarLocalization.Translate("Run as administrator")));
			}
			list.Add(new TrayMenuItem(2, GlimbarLocalization.Translate("Pin to taskbar"), enabled: !(_settings.TaskbarPins ?? Array.Empty<TaskbarPin>()).Any((TaskbarPin pin) => IsSamePath(pin.Path, path))));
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
					case 7:
						UnpinWindowsStartApp(path);
						break;
				}
			});
		}

		private bool IsStartPinned(string path)
		{
			return _windowsStartPinnedApps.Any(app => IsSamePath(app.ShellPath, path));
		}

		private void UnpinWindowsStartApp(string path)
		{
			if (!IsStartPinned(path))
				return;
			_windowsStartPinnedApps = Array.AsReadOnly(_windowsStartPinnedApps.Where(app => !IsSamePath(app.ShellPath, path)).ToArray());
			RequestViewRefresh();
			RunOnDedicatedThread(_window.Dispatcher,
				() => WindowsStartPinService.UnpinFromStart(path),
				result =>
				{
					if (!result.Success)
					{
						AppLogger.Log("Start: " + (result.Error ?? "the Windows Start unpin could not be completed."));
						ResolveWindowsStartPinnedApps();
						RequestViewRefresh();
						RefreshWindowsStartPins(invalidateCache: true);
					}
					else
					{
						AppLogger.Log("Start: " + ResolveTargetTitle(path) + " was unpinned from Windows Start.");
						// StartMenuExperienceHost commits the change asynchronously; let it settle before reading the layout again.
						RefreshWindowsStartPins(invalidateCache: true, delayMilliseconds: 250);
					}
				},
				"Start: Windows Start unpin command failed",
				() =>
				{
					ResolveWindowsStartPinnedApps();
					RequestViewRefresh();
					RefreshWindowsStartPins(invalidateCache: true);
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
