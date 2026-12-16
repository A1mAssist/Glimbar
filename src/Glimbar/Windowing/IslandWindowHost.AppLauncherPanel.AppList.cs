using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private const string NonLetterGroup = "#";
		private const int LetterPickerColumns = 7;

		private FrameworkElement BuildAllAppsList(IReadOnlyList<StartMenuCatalogItem> items, string? initial, out FrameworkElement? selectedHeading)
		{
			StackPanel appList = new StackPanel
			{
				Margin = new Thickness(0.0, 18.0, 0.0, 0.0)
			};
			selectedHeading = null;
			var sortedItems = StartMenuAppAlphabet.Sort(items, item => item.Name);
			StartMenuCatalogItem? openedFolder = _openedStartFolder;
			foreach (var group in sortedItems.GroupBy(item => StartMenuAppAlphabet.GetInitial(item.Name)))
			{
				string key = group.Key;
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = key,
						Foreground = _accentTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						FontWeight = FontWeights.SemiBold,
						Margin = new Thickness(10.0, 4.0, 10.0, 4.0)
					},
					HorizontalAlignment = HorizontalAlignment.Left,
					Margin = new Thickness(0.0, (appList.Children.Count != 0) ? 10 : 0, 0.0, 2.0),
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate(),
					ToolTip = GlimbarLocalization.Translate("Jump to a letter")
				};
				button.Click += delegate
				{
					BuildAllAppsLetterPicker();
				};
				appList.Children.Add(button);
				if (key == initial)
				{
					selectedHeading = button;
				}
				foreach (StartMenuCatalogItem item in group)
				{
					if (item.IsFolder && item.Apps is { } folderApps)
					{
						StackPanel folderContent = new StackPanel
						{
							Orientation = Orientation.Horizontal
						};
						FrameworkElement folderGlyph = CreateStartFolderGlyph();
						folderGlyph.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
						folderGlyph.VerticalAlignment = VerticalAlignment.Center;
						folderContent.Children.Add(folderGlyph);
						folderContent.Children.Add(new TextBlock
						{
							Text = item.Name,
							Foreground = _primaryTextBrush,
							FontFamily = _bodyFontFamily,
							FontSize = 13.0,
							VerticalAlignment = VerticalAlignment.Center,
							TextTrimming = TextTrimming.CharacterEllipsis,
							FontWeight = FontWeights.SemiBold
						});
						StartMenuCatalogItem folder = item;
						Action openFolder = () => OpenStartMenuFolder(folder);
						var folderRow = CreateInteractiveRow(folderContent, new Thickness(10.0, 7.0, 10.0, 7.0), folder.Name, openFolder, null);
						appList.Children.Add(folderRow);
						_rows.Add(new AppLauncherRow(folderRow, openFolder));
						if (openedFolder is not null &&
							string.Equals(openedFolder.Name, folder.Name, StringComparison.CurrentCultureIgnoreCase))
						{
							foreach (InstalledApp folderApp in StartMenuAppAlphabet.Sort(folderApps, app => app.Name))
							{
								StackPanel expandedContent = new StackPanel
								{
									Orientation = Orientation.Horizontal
								};
								FrameworkElement expandedIcon = CreateAppTile(folderApp.ShellPath, 24.0);
								expandedIcon.Margin = new Thickness(14.0, 0.0, 12.0, 0.0);
								expandedIcon.VerticalAlignment = VerticalAlignment.Center;
								expandedContent.Children.Add(expandedIcon);
								expandedContent.Children.Add(new TextBlock
								{
									Text = folderApp.Name,
									Foreground = _primaryTextBrush,
									FontFamily = _bodyFontFamily,
									FontSize = 13.0,
									VerticalAlignment = VerticalAlignment.Center,
									TextTrimming = TextTrimming.CharacterEllipsis
								});
								string expandedPath = folderApp.ShellPath;
								string expandedName = folderApp.Name;
								Action openExpanded = () => LaunchApp(expandedPath);
								var expandedRow = CreateInteractiveRow(expandedContent, new Thickness(6.0, 7.0, 10.0, 7.0), expandedName, openExpanded,
									() => ShowFolderItemMenu(expandedPath, expandedName));
								appList.Children.Add(expandedRow);
								_rows.Add(new AppLauncherRow(expandedRow, openExpanded));
							}
						}
						continue;
					}
					if (item.App is not { } app)
						continue;
					StackPanel appContent = new StackPanel
					{
						Orientation = Orientation.Horizontal
					};
					FrameworkElement icon = CreateAppTile(app.ShellPath, 24.0);
					icon.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
					appContent.Children.Add(icon);
					appContent.Children.Add(new TextBlock
					{
						Text = app.Name,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						VerticalAlignment = VerticalAlignment.Center,
						TextTrimming = TextTrimming.CharacterEllipsis
					});
					string path = app.ShellPath;
					string name = app.Name;
					Action open = () => LaunchApp(path);
					var row = CreateInteractiveRow(appContent, new Thickness(10.0, 7.0, 10.0, 7.0), name, open,
						() => ShowFolderItemMenu(path, name));
					appList.Children.Add(row);
					_rows.Add(new AppLauncherRow(row, open));
				}
			}
			return appList;
		}

		private FrameworkElement CreateStartFolderGlyph()
		{
			var tile = new Grid
			{
				Width = 24.0,
				Height = 24.0
			};
			tile.Children.Add(new System.Windows.Shapes.Rectangle
			{
				Width = 22.0,
				Height = 15.0,
				Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 200, 84)),
				RadiusX = 3.0,
				RadiusY = 3.0,
				Margin = new Thickness(0.0, 3.0, 0.0, 0.0)
			});
			tile.Children.Add(new System.Windows.Shapes.Rectangle
			{
				Width = 9.0,
				Height = 4.0,
				Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(210, 156, 52)),
				RadiusX = 2.0,
				RadiusY = 2.0,
				Margin = new Thickness(0.0, 2.0, 12.0, 0.0)
			});
			return tile;
		}

		private void BuildAllAppsLetterPicker()
		{
			_showingLetterPicker = true;
			_rows.Clear();
			_rowIndex = -1;
			var available = _startMenuItems.Select(item => StartMenuAppAlphabet.GetInitial(item.Name)).ToHashSet(StringComparer.Ordinal);
			var letters = Enumerable.Range('A', 26).Select(code => ((char)code).ToString()).Prepend(NonLetterGroup);
			UniformGrid uniformGrid = new UniformGrid
			{
				Columns = LetterPickerColumns,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			foreach (string letter in letters)
			{
				bool enabled = available.Contains(letter);
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = letter,
						Foreground = (enabled ? _primaryTextBrush : _secondaryTextBrush),
						Opacity = (enabled ? 1.0 : 0.45),
						FontFamily = _bodyFontFamily,
						FontSize = 18.0,
						FontWeight = FontWeights.SemiBold,
						HorizontalAlignment = HorizontalAlignment.Center,
						VerticalAlignment = VerticalAlignment.Center
					},
					Width = 52.0,
					Height = 52.0,
					Margin = new Thickness(3.0),
					IsEnabled = enabled,
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate()
				};
				button.Click += delegate
				{
					BuildHomeView(letter);
				};
				uniformGrid.Children.Add(button);
			}
			_contentHost.Content = uniformGrid;
		}

		private void ScrollToAppHeading(FrameworkElement? selectedHeading)
		{
			if (selectedHeading is null)
				return;
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
			{
				FrameworkElement? ancestor = selectedHeading;
				while (ancestor?.Parent is FrameworkElement parent && parent is not ScrollViewer)
					ancestor = parent;
				if (ancestor?.Parent is ScrollViewer scrollViewer)
				{
					GeneralTransform generalTransform = selectedHeading.TransformToAncestor(scrollViewer);
					scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + generalTransform.Transform(default).Y);
				}
			}));
		}
	}
}
